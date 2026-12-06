import * as THREE from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { KTX2Loader } from 'three/examples/jsm/loaders/KTX2Loader.js';
import { MeshoptDecoder } from 'three/examples/jsm/libs/meshopt_decoder.module.js';

const params = new URLSearchParams(window.location.search);
const mode = params.get('mode') || 'preview';
const isFloating = mode === 'floating';

const canvas = document.getElementById('pet-canvas');
const renderer = new THREE.WebGLRenderer({
  canvas,
  alpha: true,
  antialias: true,
  powerPreference: 'high-performance',
});
renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
renderer.setSize(window.innerWidth, window.innerHeight, false);
renderer.outputColorSpace = THREE.SRGBColorSpace;
if (isFloating) {
  renderer.setClearColor(0x000000, 0);
} else {
  renderer.setClearColor(0x0a1624, 1);
}

const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(34, window.innerWidth / Math.max(1, window.innerHeight), 0.1, 1000);
camera.position.set(0, 1.35, 3.6);

let controls = null;
if (!isFloating) {
  controls = new OrbitControls(camera, canvas);
  controls.enableDamping = true;
  controls.dampingFactor = 0.08;
  controls.target.set(0, 0.75, 0);
  controls.minDistance = 1.2;
  controls.maxDistance = 8.0;

  // Subtle Hextech circular stage grid in Preview mode
  const grid = new THREE.GridHelper(4.2, 16, 0x0ac8b9, 0x1c344d);
  grid.position.y = 0;
  scene.add(grid);
} else {
  // Forward clicks/drags on canvas to WPF DesktopPetWindow cleanly
  let downPt = null;
  let dragged = false;
  canvas.addEventListener('pointerdown', (e) => {
    if (e.button === 0) {
      downPt = { x: e.clientX, y: e.clientY };
      dragged = false;
    }
  });
  canvas.addEventListener('pointermove', (e) => {
    if (downPt && !dragged) {
      const dx = Math.abs(e.clientX - downPt.x);
      const dy = Math.abs(e.clientY - downPt.y);
      if (dx > 4 || dy > 4) {
        dragged = true;
        downPt = null;
        window.chrome?.webview?.postMessage({ type: 'drag-start' });
      }
    }
  });
  canvas.addEventListener('pointerup', () => {
    if (downPt && !dragged) {
      window.chrome?.webview?.postMessage({ type: 'pet-poke' });
    }
    downPt = null;
    dragged = false;
  });
}

// Balanced studio lighting for LoL/TFT unlit & PBR materials
scene.add(new THREE.AmbientLight(0xffffff, 1.35));
scene.add(new THREE.HemisphereLight(0xdcf4ff, 0x162436, 0.9));
const keyLight = new THREE.DirectionalLight(0xf8fcff, 1.15);
keyLight.position.set(2.5, 4.5, 3.5);
scene.add(keyLight);

const ktx2Loader = new KTX2Loader();
ktx2Loader.setTranscoderPath('./basis/');
ktx2Loader.detectSupport(renderer);

const gltfLoader = new GLTFLoader();
gltfLoader.setKTX2Loader(ktx2Loader);
gltfLoader.setMeshoptDecoder(MeshoptDecoder);

let rootGroup = null;
let mixer = null;
let clips = [];
let activeAction = null;
let modelMeshes = [];
const clock = new THREE.Clock();

const EXPR_MATERIALS = new Set([
  'eye_base', 'mouth_base',
  'eye_playful', 'mouth_playful',
  'eye_smile', 'mouth_smile',
  'eye_surprise', 'mouth_surprise',
  'eye_tongue', 'eye_scallion', 'eye_love',
  'happy', 'mouth_happy',
  'pleep', 'mouth_pleep',
  'weep', 'paste_weep', 'mouth_abdominalblackness',
  'wink', 'mouth_wink',
  'fierce',
]);

function applyExpressionForClip(clipName) {
  const n = (clipName || '').toLowerCase();
  const hasMat = (k) => modelMeshes.some((m) => m.matName === k);

  let eyeKeys = ['eye_base'];
  let mouthKeys = ['mouth_base'];
  if (n.includes('dance') || n.includes('laugh') || n.includes('celebrate')) {
    if (hasMat('eye_smile')) eyeKeys = ['eye_smile'];
    else if (hasMat('happy')) eyeKeys = ['happy'];
    if (hasMat('mouth_smile')) mouthKeys = ['mouth_smile'];
    else if (hasMat('mouth_happy')) mouthKeys = ['mouth_happy'];
  } else if (n.includes('taunt') || n.includes('tuant')) {
    if (hasMat('eye_playful')) eyeKeys = ['eye_playful'];
    else if (hasMat('wink')) eyeKeys = ['wink'];
    if (hasMat('mouth_playful')) mouthKeys = ['mouth_playful'];
    else if (hasMat('mouth_wink')) mouthKeys = ['mouth_wink'];
  } else if (n.includes('joke') || n.includes('greet') || n.includes('interact')) {
    if (hasMat('eye_love')) eyeKeys = ['eye_love'];
    else if (hasMat('pleep')) eyeKeys = ['pleep'];
    if (hasMat('mouth_smile')) mouthKeys = ['mouth_smile'];
    else if (hasMat('mouth_pleep')) mouthKeys = ['mouth_pleep'];
  } else if (n.includes('cast') || n.includes('dive') || n.includes('hurt')) {
    if (hasMat('eye_surprise')) eyeKeys = ['eye_surprise'];
    else if (hasMat('fierce')) eyeKeys = ['fierce'];
    if (hasMat('mouth_surprise')) mouthKeys = ['mouth_surprise'];
  }

  const showDoll = n.includes('doll') || n.includes('recall') || n.includes('joke');
  const showSmears = n.includes('cast');

  for (const item of modelMeshes) {
    const k = item.matName;
    if (!k) continue;
    if (k === 'smears') {
      item.mesh.visible = showSmears;
    } else if (k === 'doll') {
      item.mesh.visible = showDoll;
    } else if (EXPR_MATERIALS.has(k)) {
      item.mesh.visible = eyeKeys.includes(k) || mouthKeys.includes(k);
    } else {
      item.mesh.visible = true;
    }
  }
}

function findBestClip(hint) {
  if (!clips.length) return null;
  const tokens = String(hint || 'idle_base,idle')
    .toLowerCase()
    .split(',')
    .map((s) => s.trim())
    .filter(Boolean);
  for (const tok of tokens) {
    const exact = clips.find((c) => c.name.toLowerCase() === tok);
    if (exact) return exact;
    const part = clips.find((c) => c.name.toLowerCase().includes(tok));
    if (part) return part;
  }
  return clips[0];
}

function playClip(hint) {
  if (!mixer || !clips.length) return '';
  const clip = findBestClip(hint);
  if (!clip) return '';
  applyExpressionForClip(clip.name);
  const next = mixer.clipAction(clip);
  if (activeAction && activeAction !== next) {
    next.reset().setEffectiveTimeScale(1).setEffectiveWeight(1).play();
    activeAction.crossFadeTo(next, 0.25, true);
  } else {
    next.reset().play();
  }
  activeAction = next;
  return clip.name;
}

window.playPetAnimation = (hint) => playClip(hint);

window.loadPetModelFromBase64 = async (b64, defaultHint) => {
  const statusEl = document.getElementById('status-pill');
  if (statusEl) {
    statusEl.style.display = 'block';
    statusEl.textContent = '解析模型骨骼与纹理中...';
  }
  try {
    const binStr = atob(b64);
    const len = binStr.length;
    const bytes = new Uint8Array(len);
    for (let i = 0; i < len; i++) {
      bytes[i] = binStr.charCodeAt(i);
    }
    const gltf = await gltfLoader.parseAsync(bytes.buffer, './');
    mountParsedGltf(gltf, defaultHint, statusEl);
  } catch (err) {
    console.error('loadPetModelFromBase64 error:', err);
    if (statusEl) {
      statusEl.style.display = 'block';
      statusEl.textContent = '模型解析失败: ' + (err?.message || String(err));
    }
  }
};

function mountParsedGltf(gltf, defaultHint, statusEl) {
  if (rootGroup) {
    scene.remove(rootGroup);
    mixer?.stopAllAction();
    rootGroup = null;
    mixer = null;
    activeAction = null;
  }

  rootGroup = new THREE.Group();
  rootGroup.add(gltf.scene);

  modelMeshes = [];
  gltf.scene.traverse((obj) => {
    if (obj.isMesh) {
      const m = Array.isArray(obj.material) ? obj.material[0] : obj.material;
      modelMeshes.push({
        mesh: obj,
        matName: (m?.name || '').trim().toLowerCase(),
      });
    }
  });

  const box = new THREE.Box3().setFromObject(gltf.scene);
  const size = new THREE.Vector3();
  const center = new THREE.Vector3();
  box.getSize(size);
  box.getCenter(center);
  const maxDim = Math.max(size.x, size.y, size.z, 0.001);
  const scale = 1.65 / maxDim;
  gltf.scene.scale.setScalar(scale);
  gltf.scene.position.set(-center.x * scale, -box.min.y * scale, -center.z * scale);

  scene.add(rootGroup);
  clips = gltf.animations || [];
  mixer = new THREE.AnimationMixer(gltf.scene);

  if (controls) {
    camera.position.set(0, 1.05, 2.85);
    controls.target.set(0, 0.68, 0);
    controls.update();
  } else {
    camera.position.set(0, 0.98, 2.65);
    camera.lookAt(0, 0.68, 0);
  }

  playClip(defaultHint || 'idle_base,idle');
  window.chrome?.webview?.postMessage({
    type: 'clips-ready',
    clips: clips.map((c) => c.name),
  });
  if (statusEl) statusEl.style.display = 'none';
}

window.loadPetModel = async (modelUrl, defaultHint) => {
  const statusEl = document.getElementById('status-pill');
  if (statusEl) {
    statusEl.style.display = 'block';
    statusEl.textContent = '加载模型贴图与动作中...';
  }
  try {
    const gltf = await gltfLoader.loadAsync(modelUrl);
    mountParsedGltf(gltf, defaultHint, statusEl);
  } catch (err) {
    console.error('loadPetModel error:', err);
    if (statusEl) {
      statusEl.style.display = 'block';
      statusEl.textContent = '模型加载失败: ' + (err?.message || String(err));
    }
  }
};

window.addEventListener('resize', () => {
  const w = Math.max(1, window.innerWidth);
  const h = Math.max(1, window.innerHeight);
  camera.aspect = w / h;
  camera.updateProjectionMatrix();
  renderer.setSize(w, h, false);
});

function animate() {
  requestAnimationFrame(animate);
  const dt = Math.min(clock.getDelta(), 0.05);
  if (mixer) mixer.update(dt);
  if (controls) controls.update();
  renderer.render(scene, camera);
}
animate();

window.chrome?.webview?.postMessage({ type: 'viewer-ready' });
