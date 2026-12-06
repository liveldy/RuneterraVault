export type AppTab = 'meta' | 'esports' | 'media' | 'tools';

export interface VersionInfo {
  version: string;
  notes?: string;
  clientId?: string;
  holosOrigin?: string;
  windows?: string;
  portable?: string;
  android?: string;
  web?: string;
}

export interface AuthMeResponse {
  ok: boolean;
  sub: string;
  username: string;
  isAdmin: boolean;
  role: string;
}

export interface MetaSelectOption {
  key: string;
  label: string;
  group?: string;
}

export interface MetaChampionCatalogEntry {
  champion_id: number;
  key: string;
  slug: string;
  name_zh: string;
  title_zh: string;
  display_zh: string;
  tags_zh: string[];
  icon_url: string;
  default_lane: string;
}

export interface MetaChampionPositionMini {
  position: string;
  position_zh: string;
  win_rate: number;
  pick_rate: number;
  ban_rate: number;
  role_rate: number;
  kda: number;
  tier: number;
  tier_label: string;
  rank: number;
  play: number;
}

export interface MetaCounterMiniRef {
  champion_id: number;
  key: string;
  name_zh: string;
  icon_url: string;
  win_rate: number;
  play: number;
}

export interface MetaTierListEntry {
  champion_id: number;
  key: string;
  slug: string;
  name_zh: string;
  title_zh: string;
  display_zh: string;
  icon_url: string;
  position: string;
  position_zh: string;
  all_positions?: MetaChampionPositionMini[];
  tier: number;
  tier_label: string;
  rank: number;
  rank_delta: number;
  win_rate: number;
  pick_rate: number;
  ban_rate: number;
  kda: number;
  play: number;
  first_place_rate?: number;
  avg_place?: number;
  counters?: MetaCounterMiniRef[];
}

export interface MetaTierListResponse {
  region: string;
  region_zh: string;
  mode: string;
  mode_zh: string;
  tier_filter: string;
  tier_zh: string;
  position: string;
  patch: string;
  updated_at: string;
  data_source: string;
  items: MetaTierListEntry[];
}

export interface MetaBootstrapResponse {
  patch: string;
  ddragon_version: string;
  updated_at: string;
  data_source: string;
  regions: MetaSelectOption[];
  modes: MetaSelectOption[];
  tiers: MetaSelectOption[];
  positions: MetaSelectOption[];
  champions: MetaChampionCatalogEntry[];
  default_tier_list?: MetaTierListResponse;
}

export interface MetaChampionSpellInfo {
  slot: string;
  id: string;
  name: string;
  description: string;
  cooldown: string;
  cost: string;
  range: string;
  icon_url: string;
}

export interface MetaChampionStatsBase {
  hp: number;
  hp_per_level: number;
  mp: number;
  mp_per_level: number;
  partype: string;
  move_speed: number;
  armor: number;
  armor_per_level: number;
  magic_resist: number;
  magic_resist_per_level: number;
  attack_range: number;
  attack_damage: number;
  attack_damage_per_level: number;
  attack_speed: number;
  attack_speed_per_level: number;
  attack_rating: number;
  defense_rating: number;
  magic_rating: number;
  difficulty: number;
}

export interface MetaEntityIconRef {
  id: number;
  name_zh: string;
  icon_url: string;
  description?: string;
  gold_total?: number;
}

export interface MetaBuildOption {
  items: MetaEntityIconRef[];
  play: number;
  win: number;
  win_rate: number;
  pick_rate: number;
  first_place_rate?: number;
  avg_place?: number;
}

export interface MetaRuneNodeRef {
  id: number;
  name_zh: string;
  icon_url: string;
  description?: string;
}

export interface MetaRunePageOption {
  primary_style: MetaRuneNodeRef;
  primary_runes: MetaRuneNodeRef[];
  secondary_style: MetaRuneNodeRef;
  secondary_runes: MetaRuneNodeRef[];
  stat_shards: MetaRuneNodeRef[];
  play: number;
  win_rate: number;
  pick_rate: number;
}

export interface MetaSkillBuildOption {
  priority_text: string;
  mastery_order: string[];
  order: string[];
  play: number;
  win_rate: number;
  pick_rate: number;
}

export interface MetaMatchupEntry {
  opponent_id: number;
  opponent_key: string;
  opponent_name_zh: string;
  opponent_icon_url: string;
  play: number;
  win_rate: number;
  delta: number;
}

export interface MetaSynergyEntry {
  ally_id: number;
  ally_key: string;
  ally_name_zh: string;
  ally_icon_url: string;
  position_zh: string;
  play: number;
  win_rate: number;
  tier_label: string;
}

export interface MetaGameLengthPoint {
  bucket_label: string;
  win_rate: number;
  average_rate: number;
}

export interface MetaRegionCompareEntry {
  region: string;
  region_zh: string;
  position: string;
  tier_label: string;
  rank: number;
  win_rate: number;
  pick_rate: number;
  ban_rate: number;
  kda: number;
  play: number;
}

export interface MetaAugmentEntry {
  id: number;
  name: string;
  description: string;
  rarity: number;
  rarity_label: string;
  icon_url: string;
  tier_label: string;
  win_rate: number;
  pick_rate: number;
  performance: number;
}

export interface MetaChampionAnalyticsResponse {
  encyclopedia: {
    champion_id: number;
    key: string;
    name_en: string;
    title_zh: string;
    name_zh: string;
    display_zh: string;
    tags_zh: string[];
    icon_url: string;
    splash_url: string;
    lore: string;
    ally_tips: string[];
    enemy_tips: string[];
    stats: MetaChampionStatsBase;
    passive: MetaChampionSpellInfo;
    spells: MetaChampionSpellInfo[];
    default_lane: string;
  };
  region: string;
  region_zh: string;
  mode: string;
  mode_zh: string;
  position_zh: string;
  patch: string;
  tier_label: string;
  rank: number;
  win_rate: number;
  pick_rate: number;
  ban_rate: number;
  kda: number;
  play: number;
  positions: MetaChampionPositionMini[];
  starter_items: MetaBuildOption[];
  boots: MetaBuildOption[];
  core_items: MetaBuildOption[];
  summoner_spells: MetaBuildOption[];
  runes: MetaRunePageOption[];
  skills: MetaSkillBuildOption[];
  counters_easy: MetaMatchupEntry[];
  counters_hard: MetaMatchupEntry[];
  synergies: MetaSynergyEntry[];
  game_lengths: MetaGameLengthPoint[];
  region_comparisons: MetaRegionCompareEntry[];
  augments: MetaAugmentEntry[];
}

export interface MetaMayhemAugmentItem {
  id: number;
  name: string;
  key: string;
  description: string;
  rarity: number;
  rarity_label: string;
  icon_url: string;
  tier_label: string;
  performance: number;
  pick_rate: number;
  est_win_rate: number;
  champions: {
    champion_id: number;
    key: string;
    name_zh: string;
    icon_url: string;
    tier_label: string;
    pick_rate: number;
    est_win_rate: number;
  }[];
}

export interface MetaProAccountPreset {
  player: string;
  team: string;
  role: string;
  region: string;
  region_zh: string;
  riot_id: string;
  label: string;
  is_verified: boolean;
}

export interface MetaSummonerMatchParticipant {
  riot_id: string;
  team_key: string;
  position_zh: string;
  champion_key: string;
  champion_name_zh: string;
  champion_icon_url: string;
  kills: number;
  deaths: number;
  assists: number;
  cs: number;
  damage: number;
  gold: number;
  damage_taken?: number;
  vision_score?: number;
  cs_per_min?: number;
  dpm?: number;
  gpm?: number;
  kill_participation: number;
  is_mvp: boolean;
  is_svp: boolean;
  op_score: number;
  result: string;
  items: MetaEntityIconRef[];
  spells: MetaEntityIconRef[];
}

export interface MetaSummonerMatchEntry {
  game_id: string;
  created_at: string;
  game_type: string;
  game_map: string;
  duration_sec: number;
  average_tier: string;
  result: string;
  focus: MetaSummonerMatchParticipant;
  participants: MetaSummonerMatchParticipant[];
}

export interface MetaSummonerProfileResponse {
  riot_id: string;
  region: string;
  region_zh: string;
  level: number;
  profile_icon_url: string;
  pro_nickname?: string;
  pro_team?: string;
  estimated_mmr: number;
  mmr_grade: string;
  mmr_tier_hint: string;
  avg_op_score: number;
  recent_win_rate: number;
  avg_kda_ratio: number;
  avg_kda_line: string;
  avg_kp: number;
  avg_dmg_share: number;
  avg_cs_per_min: number;
  avg_dpm: number;
  avg_gpm: number;
  mvp_count: number;
  svp_count: number;
  ranks: {
    queue_type: string;
    tier: string;
    division: string;
    lp: number;
    wins: number;
    losses: number;
    win_rate: number;
    tier_icon_url: string;
  }[];
  top_champions: {
    champion_id: number;
    key: string;
    name_zh: string;
    icon_url: string;
    play: number;
    win: number;
    lose: number;
    win_rate: number;
    kda: string;
    avg_op_score: number;
  }[];
  recent_matches: MetaSummonerMatchEntry[];
}

export interface MetaTftItemRef {
  api_name: string;
  name: string;
  description: string;
  icon_url: string;
}

export interface MetaTftBootstrapResponse {
  patch: string;
  set_number: number;
  decks: {
    id: string;
    name: string;
    tier: string;
    op_score: number;
    cost: number;
    team_code: string;
    avg_place: number;
    top4_rate: number;
    win_rate: number;
    pick_rate: number;
    traits: { name: string; count: number; style: string; icon_url: string }[];
    units: {
      name: string;
      cost: number;
      tier: number;
      icon_url: string;
      items: MetaTftItemRef[];
    }[];
  }[];
  champions: {
    name: string;
    cost: number;
    icon_url: string;
    tier: string;
    avg_place: number;
    top4_rate: number;
    win_rate: number;
    bis_items: MetaTftItemRef[];
  }[];
  augments: {
    name: string;
    tier_label: string;
    description: string;
    icon_url: string;
  }[];
}

export interface EsportsTournamentSummary {
  overview_page: string;
  event_type: string;
  code: string;
  name: string;
  name_zh: string;
  year: number;
  country_zh?: string;
  prizepool?: string;
  champion?: string;
  champion_zh?: string;
  champion_logo_url?: string;
  runner_up?: string;
  runner_up_zh?: string;
  finals_mvp?: string;
  league_logo_url?: string;
}

export interface EsportsHonorItem {
  event_type: string;
  code: string;
  year: number;
  title: string;
  team_zh: string;
  is_champion: boolean;
  is_mvp: boolean;
}

export interface EsportsPlayerSummary {
  id: string;
  display_name: string;
  name_zh: string;
  role_zh: string;
  team_zh: string;
  team_logo_url?: string;
  region_zh: string;
  country_zh?: string;
  portrait_url?: string;
  worlds_championships: number;
  msi_championships: number;
  best_honor_label: string;
}

export interface EsportsOverviewResponse {
  worlds: EsportsTournamentSummary[];
  msi: EsportsTournamentSummary[];
  hot_players: EsportsPlayerSummary[];
  total_players: number;
  region_facets: string[];
  role_facets: string[];
  updated_at: string;
}

export interface EsportsTournamentDetailResponse {
  summary: EsportsTournamentSummary;
  standings: {
    place_label?: string;
    place_number: number;
    team_zh: string;
    team_logo_url?: string;
    region_zh?: string;
    prize_usd?: string;
    roster?: { player_id: string; display_name: string; role_zh: string; portrait_url?: string }[];
  }[];
  matches: {
    match_id: string;
    tab: string;
    round: string;
    best_of: string;
    team1_zh: string;
    team1_logo?: string;
    team2_zh: string;
    team2_logo?: string;
    score1: string;
    score2: string;
    winner: string;
    datetime_utc: string;
    bilibili_url?: string;
    youtube_url?: string;
  }[];
  champion_stats: {
    champion: { key: string; name_zh: string; icon_url: string };
    picks: number;
    bans: number;
    wins: number;
    win_rate: number;
    presence_pct: number;
  }[];
}

export interface EsportsPlayerDetailResponse {
  summary: EsportsPlayerSummary;
  birthdate?: string;
  residency_zh?: string;
  soloqueue_ids?: string[];
  honors: EsportsHonorItem[];
  appearances: {
    tournament_page: string;
    tournament_name: string;
    code: string;
    year: number;
    team_zh: string;
    role_zh: string;
    place: string;
    prize_usd?: string;
  }[];
  career_stats: {
    games: number;
    wins: number;
    win_rate: number;
    kda: number;
    avg_kills: number;
    avg_deaths: number;
    avg_assists: number;
    unique_champions: number;
  };
  champion_pool: {
    champion: { key: string; name_zh: string; icon_url: string };
    games: number;
    wins: number;
    win_rate: number;
    kda: number;
  }[];
  recent_games: {
    tournament_name: string;
    team: string;
    opponent: string;
    champion: { key: string; name_zh: string; icon_url: string };
    win: boolean;
    kills: number;
    deaths: number;
    assists: number;
    gamelength: string;
  }[];
}

export interface EsportsClubSummary {
  id: string;
  name: string;
  short: string;
  display_name: string;
  region: string;
  region_zh: string;
  logo_url?: string;
  worlds_titles: number;
  msi_titles: number;
  appearances: number;
  best_honor_label: string;
  active_roster?: EsportsPlayerSummary[];
}

export interface EsportsClubDetailResponse {
  summary: EsportsClubSummary;
  coach?: string;
  history: {
    overview_page: string;
    code: string;
    name: string;
    year: number;
    place_label: string;
    prize_usd?: string;
  }[];
  roster: EsportsPlayerSummary[];
  champion_stats: {
    champion: { key: string; name_zh: string; icon_url: string };
    picks: number;
    win_rate: number;
  }[];
}

export interface EsportsTftOverviewResponse {
  tournaments: {
    page: string;
    name: string;
    short_name: string;
    year: number;
    country_zh?: string;
    prizepool_usd?: string;
    champion?: string;
    runner_up?: string;
  }[];
  top_players: {
    rank: number;
    player: string;
    country_zh: string;
    titles: number;
    top4_count: number;
    appearances: number;
    latest_event: string;
  }[];
}

export interface MediaVideoEntry {
  id: string;
  youtube_url: string;
  title_en: string;
  title_zh: string;
  category: string;
  category_zh: string;
  duration_sec: number;
  published_at: string;
  cover_url: string;
}

export interface MediaPrepareResponse {
  id: string;
  status: string;
  progress: number;
  quality?: string;
  stream_url?: string;
  message?: string;
}

export interface ToolDescriptor {
  id: string;
  name: string;
  englishName: string;
  iconKey: string;
  iconUrl: string;
  desktopOnly: boolean;
}

export interface MixerBandSummary {
  bandKey: string;
  traitNameZh: string;
  traitIconUrl: string;
  genreZh: string;
  accentHex: string;
  tierSteps: string;
}

export interface StemVariant {
  band: string;
  layer: string;
  act: string;
  phase: string;
  tier: string;
  file: string;
  audioPath: string;
  bpm: number;
  loopSeconds: number;
  loopBars: number;
}

export interface MixerUnitTrack {
  id: string;
  championId: string;
  championName: string;
  bandKey: string;
  traitNameZh: string;
  traitIconUrl: string;
  championIcon: string;
  layerRole: string;
  layerLabelZh: string;
  instrumentZh: string;
  defaultTier: string;
  accentHex: string;
  defaultActive: boolean;
  pitchMode: string;
  stems: StemVariant[];
}

export interface MixerCatalogResponse {
  ok: boolean;
  actMeta: Record<string, { act: string; labelZh: string; bpm: number; key: string; loopSeconds: number; loopBars: number }>;
  bands: MixerBandSummary[];
  tracks: MixerUnitTrack[];
  totalStems: number;
}

export interface ChampionQuoteRecord {
  id: string;
  championId: string;
  championAlias: string;
  championName: string;
  category: string;
  text: string;
  iconUrl: string;
  audioKind: string;
  audioPath: string;
  updatedBy?: string;
  updatedAt: string;
}

export interface QuoteChampionItem {
  championId: string;
  alias: string;
  nameZh: string;
  iconUrl: string;
  chooseAudio: string;
  banAudio: string;
}

export interface QuotesListResponse {
  ok: boolean;
  canEdit: boolean;
  items: ChampionQuoteRecord[];
  champions: QuoteChampionItem[];
}
