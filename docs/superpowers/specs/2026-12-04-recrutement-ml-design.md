# Onglet Recrutement — clustering et recommandation ML

Date : 2026-12-04
Statut : design approuvé, prêt pour planification
Révision : 2 (intègre la relecture constructeur)

## 1. Intention

Porter dans HandWStat le modèle de recrutement développé en mémoire (projet
`Projet-recrutement-handball-ML`) : une segmentation des joueuses en profils-types
(K-Means), une recherche de joueuses similaires (KNN), et une recherche multicritère
à score de compatibilité pondéré.

La différence essentielle avec le projet Python : les clusters ne sont pas livrés figés
dans un CSV. Ils sont **recalculés à partir des statistiques que l'API expose pour le
scope affiché** (compétition, saison, journée). Changer de scope change les profils,
parce que les profils-types d'un championnat ne sont pas ceux d'un autre.

## 2. Objectifs

- Un onglet `Recrutement` avec trois sous-onglets partageant un seul moteur :
  **Profils** (carte des profils-types), **Similarité** (KNN depuis une joueuse),
  **Recherche** (filtres + score pondéré).
- Les joueuses de champ et les gardiennes sont traitées par **deux modèles distincts**,
  chacun alimentant les trois vues.
- Deux modes de normalisation, **/60 minutes** et **/match**, à bascule manuelle, parce
  que le temps de jeu n'est pas importé sur toutes les saisons (§5, §6.4).
- Le nombre de clusters est choisi sur les données, pas codé en dur.
- Les clusters sont **déterministes** : même scope, même mode, même résultat, à chaque
  chargement.
- Chaque profil porte un nom lisible **et** ses centroïdes chiffrés, pour qu'un coach
  puisse contester l'étiquette.
- Deux requêtes API par scope, pas une par joueuse.

## 3. Non-objectifs

- **Disponibilité / fin de contrat.** Le CSV du mémoire porte une colonne
  `libre_fin_annee` (73 joueuses sur 201). Cette donnée n'existe nulle part dans l'API
  et elle est explicitement hors périmètre. Aucun filtre de disponibilité ne sera
  proposé — ne pas en inventer un à moitié alimenté.
- **7m obtenus et sanctions obtenues.** Deux des 19 features du mémoire. Voir §6.3 :
  indisponibles en bulk, abandonnées sciemment.
- **Bascule automatique entre /60 et /match.** Le mode est toujours choisi par
  l'utilisateur et affiché en permanence. Un basculement automatique produirait des
  clusters calculés sur des bases différentes sans que personne le remarque, et deux
  scopes affichés dans deux modes ne sont pas comparables.
- **PCA.** `knn.py` en utilisait une (`n_components=0.95`), les notebooks 02 et 03 non.
  Abandonnée : sur 15 features et 200+ joueuses elle n'apporte rien numériquement, et
  elle détruirait l'étiquetage automatique des clusters, qui a besoin d'axes lisibles.
  Une projection 2-D est utilisée pour l'affichage seulement (§7.7).
- Écriture vers l'API. L'onglet est en lecture seule.
- Suivi multi-saison d'une joueuse (déjà couvert par les pages Athletes / Lab).

## 4. Anti-objectifs

Ce qui ferait échouer la fonctionnalité même si elle marche techniquement :

- Afficher un numéro de cluster sans dire ce qu'il contient.
- Des clusters qui changent de place entre deux rechargements du même scope.
- Un score de compatibilité qui change de sens quand on ajoute un filtre
  (le code Python a ce défaut — voir §7.6).
- Une gardienne classée dans le même espace qu'une ailière.
- Un profil construit sur 3 joueuses présenté avec la même autorité qu'un profil
  construit sur 80.
- Des /60 calculés sur un temps de jeu partiel, qui restent plausibles à l'écran tout en
  étant faux d'un facteur 2 ou 3 (§5, §7.5).

## 5. Contraintes

| Contrainte | Conséquence |
|---|---|
| .NET MAUI Blazor Hybrid, TFM `net10.0-android/ios/maccatalyst/windows` | ML.NET écarté : non fiable sur iOS/Android AOT, soit 2 des 4 cibles. |
| Aucune dépendance ML dans le repo aujourd'hui | Le moteur est du C# pur, sans nouveau paquet NuGet. |
| Toutes les analytics de l'app sont calculées côté client par des builders statiques (`Services/Analytics/`) | Le moteur de recrutement suit le même modèle ; ne pas introduire le premier écran à dépendre d'un calcul serveur. |
| **Temps de jeu importé à 99,5 % en 2024-2025 mais 4,1 % en 2025-2026** ([PLAYER_TIME_COVERAGE_REPORT.md:27-32](../../time-audit/PLAYER_TIME_COVERAGE_REPORT.md#L27-L32)) — 163 matchs ont des événements et zéro ligne `timeplayers` | Le mode /60 est inopérant sur la saison en cours. D'où le mode /match (§6.4) et la porte de couverture (§7.5). |
| `MatchesPlayed` (issu de `matchevents`) et `MatchesWithPlayingTime` (issu de `timeplayers`) sont deux champs distincts, par règle métier ([06-total-rebuild-audit.md:225-231](../../ux-redesign/06-total-rebuild-audit.md#L225-L231)) | Un /60 calculé sur des compteurs tous-matchs divisés par des minutes partielles est gonflé. Porte de couverture obligatoire. |
| Lignes sentinelles `PlayingTime = 13:00:00` dans la base ([PLAYER_TIME_SEMANTICS.md](../../time-audit/PLAYER_TIME_SEMANTICS.md)) ; l'API filtre déjà > 90 min ([PLAYER_TIME_FALLBACK_DECISION.md](../../time-audit/PLAYER_TIME_FALLBACK_DECISION.md) correction 3) | Le moteur applique la même garde côté client (§7.5). |
| Les cohortes du projet retirent volontairement le filtre équipe ([06-total-rebuild-audit.md:241-244](../../ux-redesign/06-total-rebuild-audit.md#L241-L244)) | `TeamId` est retiré de la clé de cohorte (§7.1). |
| `AnalyticsCalculationService` impose `double?` avec `null` = NotApplicable, jamais `0` ([AnalyticsCalculationService.cs:3-15](../../../Services/Analytics/AnalyticsCalculationService.cs#L3-L15)) | Les features doivent respecter ce contrat et l'imputation doit être explicite (§7.3). |
| Pas de route bulk sur l'API v2 ([PLAYER_TABLE_V2_AUDIT.md:63](../../dashboard/PLAYER_TABLE_V2_AUDIT.md#L63)) | Les features exclusivement v2 sont inatteignables sans N+1. |
| `HandWStat.Tests.csproj` n'a **pas** de `ProjectReference` : il lie les sources une par une en `<Compile Include>` | Chaque nouveau fichier `Services/Recruitment/*.cs` et `Models/Recruitment/*.cs` doit y être ajouté explicitement. |
| 1165 tests existants, analytics déterministes | Le clustering doit être reproductible, sinon il est intestable. |

## 6. Approches

### 6.1 Où tourne le ML — retenu : C# pur dans l'app, entraîné à la volée

À chaque changement de scope : 2 appels API, standardisation, K-Means++, index KNN.
Sur 200-800 joueuses × 15 features, le calcul est de l'ordre de la milliseconde.

*Alternative considérée : un endpoint dans HandballManagerAPI.* Mutualiserait le calcul
et permettrait de garder scikit-learn. Écartée : ça sort du repo, impose un déploiement et
un contrat de plus, et ce serait le premier écran de l'app à casser le modèle « analytics
côté client ». Redevient pertinente le jour où des clusters stables doivent être publiés
pour tous les clubs — c'est une autre fonctionnalité.

*Écartée : ML.NET.* Pas fiable sur iOS/Android AOT.

*Écartée : export ONNX du modèle sklearn.* Figerait les clusters sur les données
2024-2025 du mémoire, soit l'inverse de la demande.

### 6.2 Nommage des clusters — retenu : étiquetage dérivé des centroïdes + chiffré affiché

K-Means ne produit que des numéros, et si k est choisi sur les données ils changent d'un
scope à l'autre. Les noms du mémoire (« stars offensives », « spécialistes défense ») sont
écrits à la main sur un run précis et ne peuvent pas être recollés.

Le nom est donc **déduit** des z-scores dominants du centroïde (§7.5), et le tableau des
centroïdes est affiché à côté.

*Alternative considérée : pas de nom, « Profil 1 » + ses 4 stats marquantes.* Honnête et
sans risque, mais sec à lire. Retenue partiellement : c'est le chiffré affiché à côté du nom.

### 6.3 Les 4 features manquantes — retenu : 2 appels bulk

`POST api/Stats/compare/players` accepte une liste d'IDs et renvoie tous les blocs
thématiques en une réponse ([StatsApiClient.cs:129](../../../Services/Api/StatsApiClient.cs#L129)).
Enchaîné après `api/Stats/players`, il livre 4 des 6 features absentes du DTO global.
Le pattern exact — liste complète des IDs puis un seul `ComparePlayersAsync` — tourne déjà
dans [TeamOfTheDayService.cs:104-130](../../../Services/TeamOfTheDayService.cs#L104-L130),
et c'est la stratégie documentée du projet
([HANDWSTAT_ANALYTICS_CALL_STRATEGY.md:48](../../integration/api-v2-final/HANDWSTAT_ANALYTICS_CALL_STRATEGY.md#L48)).

Restent 2 features réellement inatteignables : **7m obtenus** et **sanctions obtenues**,
marquées `DATA_UNAVAILABLE en V1` dans
[PlayerTableMapper.cs:73-74](../../../Services/PlayerTableMapper.cs#L73-L74), présentes
seulement en v2 par joueuse, sans route bulk. Elles pèsent 0,05 chacune dans la
pondération du notebook 05 ; payer ~200 requêtes mobiles pour 10 % du score est un
mauvais échange. **Abandonnées.**

### 6.4 Normalisation — retenu : /60 et /match, bascule manuelle

Le mémoire normalise à 60 minutes, et c'est la bonne mesure pour du recrutement : c'est
elle qui fait ressortir une joueuse efficace peu utilisée, exactement le profil qu'un
recruteur cherche. Mais elle est inopérante sur 2025-2026, où le temps de jeu n'est pas
importé.

Un sélecteur expose donc les deux modes, avec un badge de mode permanent. Le même moteur,
les mêmes features, un dénominateur différent.

*Alternative considérée : /60 seul avec un refus honnête sur les scopes non couverts.*
Fidèle au mémoire, mais laisse l'onglet vide sur la saison en cours.
*Alternative considérée : /match seul.* Marche partout et c'est la recommandation du
projet pour ce même problème ([PLAYER_POSITION_PROFILE_FEASIBILITY.md:311-314](../../PLAYER_POSITION_PROFILE_FEASIBILITY.md#L311-L314)),
mais sous-évalue systématiquement les joueuses peu utilisées.
*Écartée : bascule automatique selon la couverture.* Voir §3.

### 6.5 Features redondantes — retenu : 15 features clusterisées, 17 affichées

`TotalGoals = GoalCount + PenaltyGoalCount` ([AnalyticsCalculationService.cs:21](../../../Services/Analytics/AnalyticsCalculationService.cs#L21)),
donc `goals_60` est exactement la somme de `goals_in_play_60` et `goals_7m_60`. De même
`pct_tirs` est un composite de `pct_dans_le_jeu` et `pct_7m`. Dans un K-Means euclidien
standardisé, ces deux features donnent au volume offensif un poids double dans chaque
distance, et la PCA qui aurait absorbé la colinéarité a été écartée (§3).

`goals_60` et `pct_tirs` sont donc **retirées du calcul des distances**, et **conservées
partout ailleurs** : affichage, radars, tableaux, et score de compatibilité (§7.6). La
redondance est un défaut en apprentissage non supervisé, pas dans un vecteur de
préférences qu'un coach assume.

*Alternative considérée : garder les 17 du mémoire.* Les clusters du mémoire ont été
interprétés sur cette base, mais ils se séparent alors surtout sur « marque beaucoup /
marque peu », avec moins de relief sur la défense et la création.

## 7. Conception

### 7.1 Chargement — deux appels, un cache par scope

```
AnalysisScopeService.Current ──► RecruitmentModelService
                                  │
      ① GET  api/Stats/players ───┤   volumes, minutes, /60 de base, poste, âge, IsGoalkeeper
      ② POST api/Stats/compare/players ─┤   Defense, Offense, Sanctions, Goalkeeper
                                  ▼
                         deux RecruitmentModel
                    (joueuses de champ) (gardiennes)
```

② reçoit **tous** les `PlayerId` renvoyés par ①.

**Clé de cohorte.** `CompetitionId` + `Season` + `Day` + mode de normalisation +
préréglage d'éligibilité. **`TeamId` est volontairement exclu**, comme dans toutes les
autres cohortes du projet : une équipe compte 15 à 20 joueuses, donc l'inclure placerait
chaque scope d'équipe sous le plancher de 30 et viderait de sens le filtre « même équipe
exclue » du KNN. Quand une équipe est sélectionnée globalement, la cohorte reste le
championnat et un `ScopeSummaryBar` l'indique ; l'équipe sert alors à mettre en évidence
ses joueuses dans les résultats, pas à restreindre le calcul.

Le cache est invalidé sur `AnalysisScopeService.Changed`.

`RecruitmentModelService` est un singleton DI (il porte de l'état et des I/O), enregistré
dans `MauiProgram.cs` aux côtés de `StatsDashboardService`. Tout le calcul mathématique
reste en classes statiques pures, testables sans HTTP.

### 7.2 Dénominateur

Une seule fonction décide du dénominateur, pour les deux modèles et toutes les features :

| Mode | Dénominateur | Facteur |
|---|---|---|
| `/60` | `PlayingTimeMinutes` | `× 60` |
| `/match` | `MatchesPlayed` | `× 1` |

En mode `/60`, les valeurs déjà calculées par l'API sont reprises via
`AnalyticsCalculationService.NormalizeApiPer60`, qui convertit le `0.0` du backend en
`null` quand le temps de jeu est inconnu
([ligne 179](../../../Services/Analytics/AnalyticsCalculationService.cs#L179)). En mode
`/match`, elles sont recalculées depuis les compteurs bruts.

Les features de taux (`pct_dans_le_jeu`, `pct_7m`, `ratio_pd/pdb`, `save_rate`,
`penalty_save_rate`) sont **indépendantes du mode** : ce sont déjà des ratios.

### 7.3 Features — joueuses de champ

**Clusterisées (15)**

| # | Feature (mémoire) | Source | Champ |
|---|---|---|---|
| C1 | `goals_in_play_60` | ① | `GoalCount` (jeu ouvert seul) |
| C2 | `goals_7m_60` | ① | `PenaltyGoalCount` |
| C3 | `assists_60` | ① | `AssistCount` / `AssistsPer60` |
| C4 | `turnovers_60` | ① | `TurnoverCount` / `TurnoversPer60` |
| C5 | `interceptions_60` | ① | `InterceptionCount` / `InterceptionsPer60` |
| C6 | `sanctions_conceded_60` | ① | `SanctionCount` / `SanctionsPer60` |
| C7 | `pct_dans_le_jeu` | ① | `ComputeOpenPlaySuccessRate(GoalCount, OpenShotAttempts)` — CAT-04 |
| C8 | `pct_7m` | ① | `PenaltySuccessRate` |
| C9 | `ratio_pd/pdb` | ① | `ComputeAssistTurnoverRatio(AssistCount, TurnoverCount)` — CAT-05 |
| C10 | `missed_shots_60` | ② | `Offense.TirsRates` |
| C11 | `missed_7m_60` | ② | `Offense.PenaltyRate` (7m ratés) |
| C12 | `blocks_60` | ② | `Defense.Contres` |
| C13 | `neutralisations_60` | ② | `Defense.Neutralisations` |
| C14 | `offensive_fouls_provoked_60` | ② | `Defense.PassageForce` |
| C15 | `penalties_conceded_60` | ② | `Sanctions.PenaltyConcede` |

**Affichées mais non clusterisées (2)** — voir §6.5

| # | Feature | Source | Champ |
|---|---|---|---|
| D1 | `goals_60` | ① | `TotalGoals` (= C1 + C2) |
| D2 | `pct_tirs` | ① | `ShotSuccessRate` |

⚠ C14 : `Defense.PassageForce` et le `OffensiveFoulsDrawn` de la v2 couvrent le **même**
événement métier. Ne jamais cumuler les deux
([AnalyticsV3Catalog.cs:174-176](../../../Models/Analytics/AnalyticsV3Catalog.cs#L174-L176)).

**Imputation.** Le Python fait `fillna(0)` sur les valeurs brutes, ce qui classe une
joueuse sans donnée au même endroit qu'une joueuse à production nulle. On ne reproduit pas
ça : une feature `null` est imputée **à la moyenne de la cohorte**, soit `0` *après*
standardisation — c'est-à-dire « neutre », pas « mauvais ». Concerne surtout C9, indéfinie
quand la joueuse n'a aucune perte de balle. Le nombre de features imputées par joueuse est
conservé et affiché dans sa fiche.

**Échelle des taux.** Les fixtures du dépôt traitent `GoalkeeperSaveRate` à la fois en 0-1
([TeamOfTheDayModelTests.cs:140](../../../HandWStat.Tests/TeamOfTheDayModelTests.cs#L140))
et en 0-100
([PlayerSheetExportV2Tests.cs:464](../../../HandWStat.Tests/PlayerSheetExportV2Tests.cs#L464)),
tandis que l'UI appende `%` sans multiplier. Toutes les features de taux sont ramenées à
0-100 à l'extraction. Sans effet sur le clustering (la standardisation est invariante
d'échelle), indispensable pour l'affichage et pour les seuils saisis par l'utilisateur.

### 7.4 Features — gardiennes (9)

Sources : bloc `Goalkeeper` de ② et `PlayerGlobalStatsDto` de ①.

| # | Feature | Champ | Sens |
|---|---|---|---|
| G1 | `saves_60` | `Arrets` | + |
| G2 | `penalty_saves_60` | `ArretsPenalty` | + |
| G3 | `shots_faced_60` | `TirsSubis` | neutre (exposition) |
| G4 | `goals_conceded_60` | `ButsPris` | − |
| G5 | `penalty_goals_conceded_60` | `ButsPenalty` | − |
| G6 | `save_rate` | `TauxArret` | + |
| G7 | `penalty_save_rate` | `ArretsPenalty / (ArretsPenalty + ButsPenalty)`, `null` si dénominateur 0 | + |
| G8 | `ball_losses_60` | `PerteDeBalle + MauvaisePasse` | − |
| G9 | `relaunch_assists_60` | `PasseDecisives` | + |

Pourquoi un modèle séparé : `goals_in_play_60`, `assists_60` et `pct_dans_le_jeu` sont
structurellement nuls pour une gardienne. Un K-Means unique découperait « les gardiennes »
comme un cluster trivial et ne dirait rien sur elles. L'app applique déjà cette séparation
ailleurs (`IsGoalkeeper`, `GoalkeeperAnalyticsBuilder`, l'avertissement champ/gardienne de
Compare). **La similarité KNN ne traverse jamais les deux groupes.**

### 7.5 Le moteur

**Éligibilité.** Elle dépend du mode, parce que le mode /60 dépend d'une donnée
incomplète. `MatchesWithPlayingTime` et `MatchesPlayed` sont bien deux champs différents.

| Mode | Préréglage | Condition |
|---|---|---|
| `/60` | Large (défaut) | `PlayingTimeMinutes ≥ 120` et `MatchesWithPlayingTime ≥ 5` |
| `/60` | Strict (mémoire) | `PlayingTimeMinutes ≥ 300` et `MatchesWithPlayingTime ≥ 10` |
| `/match` | Large (défaut) | `MatchesPlayed ≥ 5` |
| `/match` | Strict (mémoire) | `MatchesPlayed ≥ 10` |

**Porte de couverture, mode /60 seulement.** En plus des seuils ci-dessus :
`MatchesWithPlayingTime / MatchesPlayed ≥ 0,9`. Sans elle, une joueuse à 20 matchs joués
et 5 matchs chronométrés voit ses 15 features gonflées d'un facteur ~4 d'un seul coup, et
le résultat reste parfaitement plausible à l'écran. À 0,9, la porte réduit ce risque sans
le borner mathématiquement : les matchs non chronométrés peuvent avoir une production très
différente de la moyenne de la joueuse. Les résultats des joueuses sous couverture partielle
sont présentés comme des estimations. En 2024-2025 la couverture est de 99,5 %, donc la
quasi-totalité de la cohorte passe.

> **À vérifier en début d'implémentation** : l'API calcule-t-elle ses compteurs
> d'événements sur tous les matchs du scope, ou seulement sur les matchs chronométrés ?
> Si c'est le second cas, la distorsion n'existe pas et la porte peut être relâchée. La
> porte à 0,9 est le choix sûr en attendant la réponse.

**Garde sur les minutes aberrantes, mode /60 seulement.** Si
`PlayingTimeMinutes / MatchesWithPlayingTime > 90`, la joueuse est exclue du mode /60
(lignes sentinelles à 13 h). Elle reste éligible en mode /match.

**Sélection du mode.** Manuelle, jamais automatique. Le défaut est `/60`. L'UI affiche la
couverture temps du scope, et quand `/60` donne moins de 30 éligibles alors que `/match`
en donnerait au moins 30, elle **propose** la bascule sans la faire.

**Standardisation.** `StandardScaler` maison (moyenne/écart-type par colonne, écart-type
nul → colonne neutralisée à 0). Ajusté sur la cohorte éligible du scope et du mode courants.

**Choix de k.** Silhouette moyenne (distance euclidienne, cohérente avec K-Means) sur
k = 3..8. On retient le k de silhouette maximale, à égalité le plus petit. **Garde-fou :**
tout k produisant un cluster de moins de 3 membres ou de moins de 3 % de la cohorte est
rejeté — c'est ce qui produit les clusters à 2 et 5 joueuses du CSV du mémoire.
**Si aucun k de 3 à 8 ne passe le garde-fou, il n'y a pas de clustering** : la vue Profils
affiche un `StateCard` disant que la cohorte est trop déséquilibrée pour être segmentée.
Le garde-fou n'est jamais levé.

**K-Means.** Initialisation k-means++ avec `Random(42)`, 10 relances, on garde l'inertie la
plus faible, arrêt à 300 itérations ou déplacement < 1e-6.

**Ordre canonique.** Après convergence, les clusters sont renumérotés :

- joueuses de champ : par **production offensive décroissante du centroïde**, soit la
  somme des z de C1, C2, C3 et C7 ;
- gardiennes : par **taux d'arrêt décroissant du centroïde**, soit le z de G6 ;
- à égalité dans les deux cas : taille décroissante.

Sans cette étape, les numéros de K-Means sont arbitraires et les profils changeraient de
place entre deux chargements — et les tests seraient infalsifiables.

**Étiquetage — joueuses de champ.** On lit les z-scores du centroïde regroupés en six axes,
chaque axe étant la **moyenne** (pas la somme) des z de ses features :

| Axe | Features |
|---|---|
| Volume offensif | C1, C2 |
| Création | C3, C9 |
| Efficacité de tir | C7, C8 |
| Sécurité de balle | C4, C10, C11 (inversées) |
| Volume défensif | C5, C12, C13, C14 |
| Discipline | C6, C15 (inversées) |

**Étiquetage — gardiennes**, cinq axes :

| Axe | Features | Sens |
|---|---|---|
| Arrêt pur | G1, G6 | + |
| Spécialité 7m | G2, G7 | + |
| Exposition | G3 | neutre — ne nomme jamais seul un profil « bon » ou « mauvais » |
| Étanchéité | G4 (inversée), G5 (inversée) | + |
| Relance | G9, G8 (inversée) | + |

**Règle de nommage, commune aux deux populations.** Le nom découle du couple
(axe dominant en valeur absolue, signe de cet axe) ; quand un second axe dépasse lui aussi
le seuil de 0,5, il ajoute un qualificatif. Le signe compte : un axe dominant négatif ne
donne jamais le nom de son versant positif — un « Arrêt pur » très inférieur à la moyenne
donne « Gardienne en difficulté », pas « Mur ». Si tous les axes sont sous 0,5 en valeur
absolue → « Profil médian ». La table complète des couples (axe, signe) est en Tâche 7 du
plan d'implémentation.

Exemples, joueuses de champ : volume offensif fort + sécurité forte → « Scoreuse fiable »,
volume offensif fort + sécurité faible → « Scoreuse volumineuse », création dominante →
« Créatrice », volume défensif dominant → « Spécialiste défense ».
Exemples, gardiennes : arrêt pur dominant → « Mur », spécialité 7m dominante →
« Spécialiste 7m », relance dominante → « Relanceuse », exposition dominante →
« Gardienne très sollicitée ».

Le nom est toujours accompagné du tableau des centroïdes. Il oriente, il ne tranche pas.

**KNN.** Distance cosinus sur les vecteurs standardisés, comme le notebook 03.

⚠ Le code Python calcule `similarité = (1 − distance) × 100`. Sur des données centrées,
la distance cosinus va de 0 à 2, donc cette formule produit des pourcentages négatifs —
défaut silencieux du notebook. On utilise **`(1 − distance / 2) × 100`**, monotone et
bornée à [0, 100].

Filtres de la vue Similarité : même profil (défaut activé), même poste, même équipe exclue.

### 7.6 Score de compatibilité (sous-onglet Recherche)

Filtres durs d'abord (poste, âge max, seuils par stat, profil), puis score pondéré.

**Pondérations par défaut, joueuses de champ** — celles du notebook 05, moins les deux
features abandonnées en §6.3. Les features à sens négatif sont **inversées avant** le
min-max, ce qui rend tous les poids positifs ; la somme est ensuite renormalisée à 1 en
divisant par 0,90. Le score est donc strictement borné à [0, 100].

| Feature | Poids mémoire | Sens | Poids renormalisé |
|---|---|---|---|
| `goals_60` (D1) | 0,25 | + | 0,2778 |
| `assists_60` (C3) | 0,15 | + | 0,1667 |
| `pct_tirs` (D2) | 0,15 | + | 0,1667 |
| `interceptions_60` (C5) | 0,10 | + | 0,1111 |
| `neutralisations_60` (C13) | 0,10 | + | 0,1111 |
| `blocks_60` (C12) | 0,05 | + | 0,0556 |
| `turnovers_60` (C4) | −0,05 | inversée | 0,0556 |
| `missed_shots_60` (C10) | −0,03 | inversée | 0,0333 |
| `sanctions_conceded_60` (C6) | −0,02 | inversée | 0,0222 |

Le score utilise `goals_60` et `pct_tirs`, écartées du clustering en §6.5 : c'est voulu.
La colinéarité fausse une distance non supervisée, pas un vecteur de préférences assumé
par un coach.

**Pondérations par défaut, gardiennes** — le mémoire n'en fournit aucune. Proposition, à
valider : `save_rate` 0,35, `saves_60` 0,20, `penalty_save_rate` 0,20,
`relaunch_assists_60` 0,10, `goals_conceded_60` (inversée) 0,10, `ball_losses_60`
(inversée) 0,05.

Les deux jeux sont éditables dans l'UI et renormalisés à 1 après chaque édition.

**Normalisation min-max sur la cohorte éligible entière, avant filtrage.** Le Python
normalise sur le sous-ensemble filtré, ce qui fait que le score d'une joueuse change quand
on ajoute un filtre qui ne la concerne pas. Ici le score d'une joueuse ne dépend que
d'elle-même et du championnat, pas de ce que le coach vient de cocher. L'imputation des
`null` se fait **avant** le min-max, à la médiane de la cohorte.

### 7.7 Les trois vues

Toutes trois portent un sélecteur **Champ / Gardiennes** et le badge de mode de
normalisation.

**Profils.** Nuage de points + une carte par cluster (nom, effectif, centroïdes marquants,
joueuses représentatives = les plus proches du centre). Les axes du nuage sont des
composites lisibles en z, et **non** des composantes PCA :

- joueuses de champ : X = volume défensif, Y = volume offensif ;
- gardiennes : X = exposition, Y = arrêt pur.

Un coach doit pouvoir lire ses axes.

**Similarité.** Sélection d'une joueuse de référence, liste des voisines avec pourcentage,
radar superposé référence vs voisine sélectionnée.

**Recherche.** Barre de critères, classement par score, détail d'une joueuse au clic.

### 7.8 Fichiers

```
Models/Recruitment/RecruitmentModels.cs          records (profil, cluster, voisine, score)
Services/Recruitment/RecruitmentFeatureSet.cs    features champ + gardienne, et dénominateur
Services/Recruitment/StandardScaler.cs           pur
Services/Recruitment/KMeansClusterer.cs          pur, graine fixe, k-means++
Services/Recruitment/SilhouetteSelector.cs       pur, choix de k + garde-fou
Services/Recruitment/KnnIndex.cs                 pur, cosinus
Services/Recruitment/ClusterLabeler.cs           pur, centroïde → nom (2 tables d'axes)
Services/Recruitment/RecruitmentScoring.cs       pur, score pondéré
Services/Recruitment/RecruitmentModelService.cs  singleton DI : 2 appels + cache
Components/Pages/Recruitment.razor               @page "/recruitment"
Components/Pages/Recruitment.razor.cs            @inherits RecruitmentBase
Models/Navigation/AppNavigationCatalog.cs        + entrée "08"
MauiProgram.cs                                   + AddSingleton
HandWStat.Tests/HandWStat.Tests.csproj           + un <Compile Include> par fichier ci-dessus
HandWStat.Tests/Unit/Recruitment*Tests.cs        xUnit
```

Entrée de navigation, en suivant la convention du catalogue (libellé et kicker en anglais,
description en français **sans accents**) :

```csharp
new("recruitment", "Scouting", "Talent",
    "Profils types, similarites et recherche ciblee de joueuses.",
    "08", NavLinkMatch.Prefix, """<svg …>""")
```

Gating en tête de page comme les autres pages protégées :
`@if (!AuthService.Session.IsAuthenticated) { <AccessRequiredCard … /> }`.

### 7.9 Tests attendus

Le moteur est entièrement pur, donc testable sans HTTP :

- `StandardScaler` : colonne à écart-type nul, colonne avec `null`.
- `KMeansClusterer` : **même graine → même partition**, bit pour bit, sur un jeu figé.
- Ordre canonique : deux exécutions indépendantes donnent les mêmes numéros de cluster,
  pour le modèle champ **et** pour le modèle gardienne.
- `SilhouetteSelector` : le garde-fou rejette bien un k qui produit un cluster de 2 ; et
  une cohorte où tous les k sont rejetés ne produit **aucun** clustering.
- `ClusterLabeler` : centroïde fabriqué → nom attendu, pour chaque règle des deux tables ;
  cas « médian ». Les axes sont des moyennes, pas des sommes.
- `KnnIndex` : la similarité reste dans [0, 100] sur des vecteurs opposés (la régression
  du notebook).
- `RecruitmentScoring` : score borné à [0, 100] même avec toutes les features au pire ;
  et score d'une joueuse **inchangé** quand on ajoute un filtre qui l'exclut puis qu'on
  l'enlève.
- Features : chaque ligne de §7.3 et §7.4 vérifiée contre un DTO fabriqué, **dans les deux
  modes** ; `null` imputé à la moyenne et non à 0 ; les taux identiques entre les 2 modes.
- Dénominateur : mode /60 et mode /match sur le même DTO donnent des vecteurs cohérents
  avec le tableau §7.2.
- Porte de couverture : une joueuse à 20 matchs joués / 5 chronométrés est exclue en /60
  et retenue en /match.
- Minutes sentinelles : une joueuse à 13 h de temps de jeu est exclue en /60, retenue en
  /match.
- Cohorte : `TeamId` sélectionné ne réduit pas la cohorte.
- Gardiennes : une gardienne n'apparaît jamais dans les voisines d'une joueuse de champ.
- Éligibilité : sous 30 éligibles, pas de clustering ; sous 10, pas de similarité.

## 8. Laissé au constructeur

- Le SVG de l'icône de navigation.
- Réutiliser `ScatterChart.razor` / `MultiRadar.razor` / `PlayerList.razor` tels quels ou
  écrire un SVG dédié plus léger pour le nuage de clusters — à trancher en lisant leurs
  paramètres (`PositionProfileAxisViewModel`), l'adaptation pouvant coûter plus que le
  composant.
- Classes CSS réutilisées de `wwwroot/app.css` (`tab-bar`, `panel-head`, `player-row`,
  `kpi-tile-grid`, `badge--*`) contre un `Recruitment.razor.css` dédié.
- Éditeur de pondérations en `Drawer` ou en ligne sous la barre de critères.
- Libellés exacts des noms de profils, à partir des tables de règles de §7.5.
- Découpage en lots de la planification.

## 9. Décisions tranchées à la relecture constructeur

Pour mémoire, et pour que la provenance reste lisible.

**Tranchées par le demandeur :**

1. Deux modes de normalisation /60 et /match, à bascule manuelle (§6.4).
2. Les deux features colinéaires sortent du clustering et restent affichées (§6.5).

**Tranchées par l'auteur du design :**

3. Pondérations du notebook 05 reprises à l'identique, renormalisées après retrait des
   deux features abandonnées (§7.6).
4. Features à sens négatif inversées avant min-max → score borné à [0, 100] (§7.6).
5. Clé d'ordre canonique, table d'axes et axes de nuage propres aux gardiennes (§7.5, §7.7).
6. `TeamId` retiré de la clé de cohorte, conformément aux autres cohortes du projet (§7.1).
7. Si aucun k ne passe le garde-fou : pas de clustering, `StateCard` (§7.5).
8. Minutes plafonnées à 90/match en mode /60, comme l'API (§7.5).
9. Porte de couverture `MatchesWithPlayingTime / MatchesPlayed ≥ 0,9` en mode /60, à
   relâcher si l'API restreint déjà ses compteurs aux matchs chronométrés (§7.5).

**Non tranché, à valider :** les pondérations par défaut des gardiennes (§7.6) n'existent
pas dans le mémoire et sont une proposition.
