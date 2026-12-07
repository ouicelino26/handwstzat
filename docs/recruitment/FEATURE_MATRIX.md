# Feature Matrix — Recruitment Engine

Generated from `Services/Recruitment/RecruitmentFeatureSet.cs` (Task 2).

## Field Players — Clustered (15)

These features enter K-Means distances and KNN similarity. Order follows §7.3 (C1–C15).

| # | Code | Label | DTO source | Field | Mode | Transformation | Null condition | Test |
|---|------|-------|-----------|-------|------|----------------|----------------|------|
| C1 | `GOALS_IN_PLAY` | Buts jeu ouvert | `PlayerGlobalStatsDto` | `GoalCount` (open-play only) | /60 or /match | `NormalizeCount` | PTM ≤ 0 or MP ≤ 0 | `GoalsInPlay_UsesGlobalGoalCount` |
| C2 | `GOALS_7M` | Buts 7m | `PlayerGlobalStatsDto` | `PenaltyGoalCount` | /60 or /match | `NormalizeCount` | PTM ≤ 0 or MP ≤ 0 | `Goals7m_UsesGlobalPenaltyGoalCount` |
| C3 | `ASSISTS` | Passes decisives | `PlayerGlobalStatsDto` | `AssistCount` | /60 or /match | `NormalizeCount` | PTM ≤ 0 or MP ≤ 0 | `Assists_UsesGlobalAssistCount` |
| C4 | `TURNOVERS` | Pertes de balle | `PlayerGlobalStatsDto` | `TurnoverCount` | /60 or /match | `NormalizeCount` | PTM ≤ 0 or MP ≤ 0 | `Turnovers_UsesGlobalTurnoverCount` |
| C5 | `INTERCEPTIONS` | Interceptions | `PlayerGlobalStatsDto` | `InterceptionCount` | /60 or /match | `NormalizeCount` | PTM ≤ 0 or MP ≤ 0 | `Interceptions_UsesGlobalInterceptionCount` |
| C6 | `SANCTIONS_CONCEDED` | Sanctions | `PlayerGlobalStatsDto` | `SanctionCount` | /60 or /match | `NormalizeCount` | PTM ≤ 0 or MP ≤ 0 | `SanctionsConceded_UsesGlobalSanctionCount` |
| C7 | `OPEN_PLAY_RATE` | % tirs jeu ouvert | `PlayerGlobalStatsDto` | `GoalCount`, `OpenShotAttempts` | mode-independent | `ComputeOpenPlaySuccessRate(GoalCount, OpenShotAttempts)` → 0-100 | `OpenShotAttempts ≤ 0` | `OpenPlayRate_UsesGlobalGoalCountAndOpenShotAttempts` |
| C8 | `PENALTY_RATE` | % tirs 7m | `PlayerGlobalStatsDto` | `PenaltySuccessRate` (API-provided, 0-100 scale) | mode-independent | `NormalizeRate` (pass-through) | negative input; `PenaltyAttempts ≤ 0` | `PenaltyRate_UsesGlobalPenaltySuccessRate` |
| C9 | `ASSIST_TURNOVER_RATIO` | Ratio PD/PDB | `PlayerGlobalStatsDto` | `AssistCount`, `TurnoverCount` | mode-independent | `ComputeAssistTurnoverRatio(AssistCount, TurnoverCount)` | `TurnoverCount ≤ 0` | `AssistTurnoverRatio_UsesGlobalAssistCountAndTurnoverCount` |
| C10 | `MISSED_SHOTS` | Tirs rates | `PlayerOffenseStatsDto` | `TirsRates` ⚠ count not rate | /60 or /match | `NormalizeCount` | Offense == null; PTM ≤ 0 or MP ≤ 0 | `MissedShots_UsesOffenseTirsRates` |
| C11 | `MISSED_7M` | 7m rates | `PlayerOffenseStatsDto` | `PenaltyRate` ⚠ count not rate | /60 or /match | `NormalizeCount` | Offense == null; PTM ≤ 0 or MP ≤ 0 | `Missed7m_UsesOffensePenaltyRate` |
| C12 | `BLOCKS` | Contres | `PlayerDefenseStatsDto` | `Contres` | /60 or /match | `NormalizeCount` | Defense == null; PTM ≤ 0 or MP ≤ 0 | `Blocks_UsesDefenseContres` |
| C13 | `NEUTRALISATIONS` | Neutralisations | `PlayerDefenseStatsDto` | `Neutralisations` | /60 or /match | `NormalizeCount` | Defense == null; PTM ≤ 0 or MP ≤ 0 | `Neutralisations_UsesDefenseNeutralisations` |
| C14 | `FOULS_PROVOKED` | Fautes provoquees | `PlayerDefenseStatsDto` | `PassageForce` ⚠ never v2 OffensiveFoulsDrawn | /60 or /match | `NormalizeCount` | Defense == null; PTM ≤ 0 or MP ≤ 0 | `FoulsProvoked_UsesDefensePassageForceOnly` |
| C15 | `PENALTIES_CONCEDED` | 7m concedes | `PlayerSanctionStatsDto` | `PenaltyConcede` | /60 or /match | `NormalizeCount` | Sanctions == null; PTM ≤ 0 or MP ≤ 0 | `PenaltiesConceded_UsesSanctionsPenaltyConcede` |

## Field Players — Display-Only (2)

Excluded from K-Means distances (§6.5 — colinear with C1+C2 and C7+C8 respectively).
Present in `FeatureVector.Raw` and used in the compatibility score (§7.6).

| # | Code | Label | DTO source | Field | Mode | Transformation | Null condition | Test |
|---|------|-------|-----------|-------|------|----------------|----------------|------|
| D1 | `TOTAL_GOALS` | Buts totaux | `PlayerGlobalStatsDto` | `TotalGoals` (= GoalCount + PenaltyGoalCount) | /60 or /match | `NormalizeCount` | PTM ≤ 0 or MP ≤ 0 | `TotalGoals_UsesGlobalTotalGoals` |
| D2 | `SHOT_RATE` | % tirs global | `PlayerGlobalStatsDto` | `ShotSuccessRate` (API-provided, 0-100 scale) | mode-independent | `NormalizeRate` (pass-through) | negative input; `ShotAttempts ≤ 0` | `ShotRate_UsesGlobalShotSuccessRate` |

## Goalkeepers — All Clustered (9)

All 9 goalkeeper features enter K-Means distances. Source ② = `PlayerGoalkeeperStatsDto`; time denominators from `PlayerGlobalStatsDto`.

| # | Code | Label | DTO source | Field | Mode | Transformation | Null condition | Test |
|---|------|-------|-----------|-------|------|----------------|----------------|------|
| G1 | `GK_SAVES` | Arrets | `PlayerGoalkeeperStatsDto` | `Arrets` (open-play saves) | /60 or /match | `NormalizeCount` | Goalkeeper == null; PTM ≤ 0 or MP ≤ 0 | `GkSaves_UsesGoalkeeperArrets` |
| G2 | `GK_PENALTY_SAVES` | Arrets 7m | `PlayerGoalkeeperStatsDto` | `ArretsPenalty` | /60 or /match | `NormalizeCount` | Goalkeeper == null; PTM ≤ 0 or MP ≤ 0 | `GkPenaltySaves_UsesGoalkeeperArretsPenalty` |
| G3 | `GK_SHOTS_FACED` | Tirs subis | `PlayerGoalkeeperStatsDto` | `TirsSubis` (total shots faced) | /60 or /match | `NormalizeCount` | Goalkeeper == null; PTM ≤ 0 or MP ≤ 0 | `GkShotsFaced_UsesGoalkeeperTirsSubis` |
| G4 | `GK_GOALS_CONCEDED` | Buts encaisses | `PlayerGoalkeeperStatsDto` | `ButsPris` (open-play goals conceded) | /60 or /match | `NormalizeCount` | Goalkeeper == null; PTM ≤ 0 or MP ≤ 0 | `GkGoalsConceded_UsesGoalkeeperButsPris` |
| G5 | `GK_PENALTY_GOALS_CONCEDED` | Buts 7m encaisses | `PlayerGoalkeeperStatsDto` | `ButsPenalty` | /60 or /match | `NormalizeCount` | Goalkeeper == null; PTM ≤ 0 or MP ≤ 0 | `GkPenaltyGoalsConceded_UsesGoalkeeperButsPenalty` |
| G6 | `GK_SAVE_RATE` | Taux d'arret | `PlayerGoalkeeperStatsDto` | `Arrets + ArretsPenalty`, `TirsSubis` | mode-independent | `ComputeTotalSaveRate(Arrets+ArretsPenalty, TirsSubis)` → 0-100 | Goalkeeper == null; TirsSubis ≤ 0 | `GkSaveRate_UsesGoalkeeperArretsAndTirsSubis` |
| G7 | `GK_PENALTY_SAVE_RATE` | Taux d'arret 7m | `PlayerGoalkeeperStatsDto` | `ArretsPenalty`, `ButsPenalty` | mode-independent | `ComputePenaltySaveRate(ArretsPenalty, ArretsPenalty+ButsPenalty)` → 0-100 ⚠ denominator = penalty shots faced | Goalkeeper == null; (ArretsPenalty+ButsPenalty) ≤ 0 | `GkPenaltySaveRate_UsesGoalkeeperArretsPenaltyAndButsPenalty` |
| G8 | `GK_BALL_LOSSES` | Pertes de balle GK | `PlayerGoalkeeperStatsDto` | `PerteDeBalle + MauvaisePasse` | /60 or /match | `NormalizeCount` | Goalkeeper == null; PTM ≤ 0 or MP ≤ 0 | `GkBallLosses_UsesGoalkeeperPerteDeBalleAndMauvaisePasse` |
| G9 | `GK_RELAUNCH_ASSISTS` | Passes decisives relance | `PlayerGoalkeeperStatsDto` | `PasseDecisives` | /60 or /match | `NormalizeCount` | Goalkeeper == null; PTM ≤ 0 or MP ≤ 0 | `GkRelaunchAssists_UsesGoalkeeperPasseDecisives` |

## Field Name Traps — Confirmed from ApiContracts.cs

| Field | Trap | Confirmed value |
|-------|------|-----------------|
| `PlayerOffenseStatsDto.PenaltyRate` | Name suggests a rate; it is a **count** of missed 7m shots ("7m ratés") | int, fixture default = 74 |
| `PlayerOffenseStatsDto.TirsRates` | Name suggests a rate; it is a **count** of missed field shots ("Tirs ratés") | int, fixture default = 73 |
| `PlayerGlobalStatsDto.GoalCount` | Open-play goals **only**; `PenaltyGoalCount` holds 7m goals; `TotalGoals` = GoalCount + PenaltyGoalCount | int, fixture default = 51 |
| `PlayerDefenseStatsDto.PassageForce` | "Fautes provoquées" / offensive fouls drawn. Same event as v2 `OffensiveFoulsDrawn`. **Never summed.** | int, fixture default = 84 |
| `PlayerSanctionStatsDto.PenaltyConcede` | 7m conceded count (sanctions context) | int, fixture default = 94 |
| `PlayerGoalkeeperStatsDto.PasseDecisives`/`PerteDeBalle`/`MauvaisePasse` | Goalkeeper's own offensive contribution fields (relaunches). Present on the GK DTO. `Buts` exists but is not used by any feature. | G8 = `PerteDeBalle + MauvaisePasse`, G9 = `PasseDecisives` |

## Eligibility Rules (§7.5)

| Mode | Preset | PlayingTimeMinutes | MatchesWithPlayingTime | MatchesPlayed | CoverageGate | SentinelGuard |
|------|--------|--------------------|------------------------|---------------|--------------|---------------|
| Per60 | Large | ≥ 120 | ≥ 5 | — | MWPT/MP ≥ 0.9 | PTM/MWPT ≤ 90 |
| Per60 | Strict | ≥ 300 | ≥ 10 | — | MWPT/MP ≥ 0.9 | PTM/MWPT ≤ 90 |
| PerMatch | Large | — | — | ≥ 5 | — | — |
| PerMatch | Strict | — | — | ≥ 10 | — | — |

Coverage gate and sentinel guard apply only in Per60 mode.
