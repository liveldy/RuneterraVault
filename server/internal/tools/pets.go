package tools

import (
	"fmt"
	"net/http"
	"regexp"
	"strings"
)

var (
	validPetAlias = regexp.MustCompile(`^(?:petchibigwen|petchibiahri)$`)
	validPetID    = regexp.MustCompile(`^(?:6800[1-4]|4900[1-4])$`)
)

// ListPets returns the Khada-configured desktop pets (Chibi Gwen & Chibi Ahri) and supported animation actions.
func (s *Service) ListPets() []PetDescriptor {
	commonActions := []PetAnimationSpec{
		{Key: "idle", LabelZh: "待机动作", MatchHint: "idle_base,idle"},
		{Key: "run", LabelZh: "欢快奔跑", MatchHint: "run_haste,run_base,run"},
		{Key: "dance", LabelZh: "招牌舞蹈", MatchHint: "dance_loop,dance_in,dance"},
		{Key: "taunt", LabelZh: "俏皮嘲讽", MatchHint: "taunt,tuant"},
		{Key: "joke", LabelZh: "趣味玩笑", MatchHint: "joke"},
		{Key: "cast", LabelZh: "技能施法", MatchHint: "cast_cycle,cast_animation,cast_damage"},
		{Key: "recall", LabelZh: "回城演出", MatchHint: "recall,interact"},
		{Key: "dive", LabelZh: "飞扑跃动", MatchHint: "dive_in,dive_out"},
	}

	return []PetDescriptor{
		{
			ID:          "chibi-gwen",
			PetID:       "68001",
			Alias:       "petchibigwen",
			NameZh:      "小小格温",
			EnglishName: "Chibi Gwen",
			IconUrl:     "/api/v1/tools/pets/icon/68001",
			ModelUrl:    "/api/v1/tools/pets/model/petchibigwen/68001",
			Source:      "Khada (modelviewer.lol)",
			Actions:     commonActions,
		},
		{
			ID:          "chibi-ahri",
			PetID:       "49001",
			Alias:       "petchibiahri",
			NameZh:      "小小阿狸",
			EnglishName: "Chibi Ahri",
			IconUrl:     "/api/v1/tools/pets/icon/49001",
			ModelUrl:    "/api/v1/tools/pets/model/petchibiahri/49001",
			Source:      "Khada (modelviewer.lol)",
			Actions:     commonActions,
		},
	}
}

// ServePetIcon caches and serves Khada TFT tactician circular portraits.
func (s *Service) ServePetIcon(w http.ResponseWriter, r *http.Request) {
	id := strings.TrimSpace(r.PathValue("id"))
	if !validPetID.MatchString(id) {
		http.Error(w, "invalid pet id", http.StatusBadRequest)
		return
	}
	remote := fmt.Sprintf("https://cdn.modelviewer.lol/tft/circles/%s.webp", id)
	s.serveCachedRemoteWithFallback(w, r, []string{remote}, "pets", fmt.Sprintf("circle_%s.webp", id), "image/webp", 128)
}

// ServePetModel caches and serves Khada pre-assembled glTF/GLB models with textures, attachments, and animations.
func (s *Service) ServePetModel(w http.ResponseWriter, r *http.Request) {
	alias := strings.ToLower(strings.TrimSpace(r.PathValue("alias")))
	id := strings.TrimSpace(r.PathValue("id"))
	if !validPetAlias.MatchString(alias) || !validPetID.MatchString(id) {
		http.Error(w, "invalid pet model parameters", http.StatusBadRequest)
		return
	}
	remote := fmt.Sprintf("https://cdn.modelviewer.lol/tft/models/%s/%s/model-compressed.wasm?c=1", alias, id)
	s.serveCachedRemoteWithFallback(w, r, []string{remote}, "pets", fmt.Sprintf("%s_%s.glb", alias, id), "model/gltf-binary", 4096)
}
