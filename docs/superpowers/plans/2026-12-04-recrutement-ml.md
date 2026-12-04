# Onglet Recrutement ML — Plan d'implémentation

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Livrer un onglet Recrutement exploitable en production dans HandWStat : clustering K-Means et recommandation KNN recalculés depuis l'API, en trois sous-onglets (Profils, Similarité, Recherche), pour les joueuses de champ et les gardiennes.

**Architecture:** Moteur mathématique en classes statiques pures C# (aucune dépendance ML, aucun HTTP), orchestré par un singleton DI `RecruitmentModelService` qui fait 2 appels bulk et porte trois niveaux de cache. Une page Blazor `Recruitment.razor` avec code-behind consomme le service. Le découpage suit le pattern maison : calcul pur statique + service DI pour l'état et les I/O.

**Tech Stack:** .NET 10, MAUI Blazor Hybrid, xUnit 2.9.3, Blazor-ApexCharts 6.0.2 (déjà présent), CSS maison.

**Spec:** [docs/superpowers/specs/2026-12-04-recrutement-ml-design.md](../specs/2026-12-04-recrutement-ml-design.md)

## Global Constraints

- Cibles : `net10.0-android;net10.0-ios;net10.0-maccatalyst;net10.0-windows10.0.19041.0`. Aucun code dépendant d'une plateforme.
- **Aucun nouveau paquet NuGet.** Pas de ML.NET, pas de `Microsoft.ML`, pas d'ONNX.
- Tout calcul mathématique dans `Services/Recruitment/`, en `public static class`, testable sans HTTP.
- Contrat `double?` : `null` = NotApplicable, **jamais** `0` comme substitut. Repris de [AnalyticsCalculationService.cs:3-15](../../../Services/Analytics/AnalyticsCalculationService.cs#L3-L15).
- Graine K-Means : `42`. `nInit = 10`, `maxIter = 300`, `tol = 1e-6`.
- Plage de k : `3..8`. Garde-fou cluster : `≥ 3` membres **et** `≥ 3 %` de la cohorte.
- Similarité : `(1 - cosineDistance / 2) * 100`, bornée `[0, 100]`. Jamais `NaN` ni infini.
- Planchers de cohorte : `< 30` éligibles → pas de clustering ; `< 10` → pas de similarité.
- Porte de couverture, mode `/60` uniquement : `MatchesWithPlayingTime / MatchesPlayed ≥ 0.90`.
- Plafond minutes, mode `/60` uniquement : `PlayingTimeMinutes / MatchesWithPlayingTime ≤ 90`.
- Exactement 2 appels API par scope non caché : `GET api/Stats/players` puis `POST api/Stats/compare/players`. Aucun appel par joueuse.
- `TeamId` **exclu** de la clé de cohorte. Une équipe sélectionnée filtre l'affichage, jamais l'entraînement.
- Descriptions du catalogue de navigation en français **sans accents** ; libellé et kicker en anglais.
- Nouveaux fichiers à déclarer un par un en `<Compile Include>` dans `HandWStat.Tests.csproj` (pas de `ProjectReference`).
- **Ne jamais modifier** les 10 fichiers déjà modifiés par l'utilisateur : `Components/Pages/{Compare,Dashboard,Home,Matches,Players}.razor.css`, `Components/Pages/{Matches,Players,Teams}.razor`, `Models/Analytics/MatchFilterCatalog.cs`, `wwwroot/app.css`. Le CSS du nouvel onglet va dans `Components/Pages/Recruitment.razor.css`.
- Jamais `git add .`. Jamais `git reset --hard`. Jamais de push.

## Review Focus

Classes d'entrées que la spec implique mais qu'aucune tâche n'exerce spontanément. Chaque ligne a son test rattaché à la tâche propriétaire.

1. **Ordre d'arrivée des joueuses depuis l'API.** Rien ne garantit que `api/Stats/players` trie. Deux chargements du même scope dans un ordre différent doivent produire les mêmes clusters et les mêmes numéros. → Tâche 5, test `SelectK_IsInvariantToRowOrder` et Tâche 4 `Fit_IsInvariantToRowOrder`.
2. **Axe dominant négatif.** Un centroïde très en dessous de la moyenne sur « Arrêt pur » ne doit jamais s'appeler « Mur ». → Tâche 7, tests `Label_NegativeDominantAxis_*`.
3. **Cohorte dégénérée.** Colonne entièrement nulle, écart-type zéro, deux joueuses identiques, une seule joueuse éligible : aucun de ces cas ne doit lever ni produire `NaN`. → Tâches 3, 4, 6.
4. **Scope changé pendant un chargement.** L'utilisateur change de saison avant la fin des 2 appels ; la réponse obsolète ne doit pas écraser le modèle courant. → Tâche 9, test `GetModelAsync_StaleResponse_IsDiscarded`.
5. **Taux arrivant en 0-1 au lieu de 0-100.** Les fixtures du dépôt sont incohérentes ; un seuil utilisateur « % tirs ≥ 50 » doit se comparer à la même échelle que la donnée. → Tâche 2, test `RateFeatures_AreNormalizedTo0To100`.

---

## Task 0 : Corrections de conception et garde-fous du dépôt

Trois corrections au design, décidées avec l'utilisateur après la relecture constructeur, plus l'isolation Git. Aucun code produit.

**Files:**
- Modify: `docs/superpowers/specs/2026-12-04-recrutement-ml-design.md`
- Modify: `.gitignore`

**Interfaces:**
- Consumes: rien.
- Produces: le design corrigé, référence de toutes les tâches suivantes.

- [ ] **Step 1: Retirer l'affirmation de borne mathématique en §7.5**

Remplacer « À 0,9, la distorsion résiduelle est bornée à ~11 % » par une formulation exacte : la porte réduit le risque sans le borner, parce que les matchs non chronométrés peuvent avoir une production très différente de la moyenne de la joueuse. Les résultats des joueuses sous couverture partielle sont présentés comme des estimations.

- [ ] **Step 2: Scinder l'axe « Exposition » des gardiennes en §7.5**

L'axe actuel mélange un volume (`G3 shots_faced_60`) et une performance (`G4`, `G5` buts encaissés). Le remplacer par deux axes :

| Axe | Features | Sens |
|---|---|---|
| Exposition | G3 | neutre — ne nomme jamais seul un profil « bon » ou « mauvais » |
| Étanchéité | G4 (inversée), G5 (inversée) | + |

Les gardiennes ont donc **cinq** axes : Arrêt pur, Spécialité 7m, Exposition, Étanchéité, Relance.

- [ ] **Step 3: Documenter en §7.5 que l'étiquetage dépend du signe**

Ajouter : le nom découle du couple (axe dominant, signe de l'axe dominant). La table complète est en Tâche 7 de ce plan.

- [ ] **Step 4: Documenter en §7.3 la normalisation d'échelle des taux**

Les fixtures du dépôt traitent `GoalkeeperSaveRate` à la fois en 0-1 ([TeamOfTheDayModelTests.cs:140](../../../HandWStat.Tests/TeamOfTheDayModelTests.cs#L140)) et en 0-100 ([PlayerSheetExportV2Tests.cs:464](../../../HandWStat.Tests/PlayerSheetExportV2Tests.cs#L464)), tandis que l'UI appende `%` sans multiplier. Toutes les features de taux sont ramenées à 0-100 à l'extraction. Sans effet sur le clustering (la standardisation est invariante d'échelle), indispensable pour l'affichage et pour les seuils saisis par l'utilisateur.

- [ ] **Step 5: Ajouter `publish/` et le raccourci au `.gitignore`**

`bin/` et `obj/` sont déjà couverts (lignes 2-3) ; `publish-*/` ne couvre pas `publish/`. Ajouter `publish/` et `*.lnk`.

- [ ] **Step 6: Vérifier que le dépôt est propre vis-à-vis des artefacts**

Run: `git status --short`
Expected: `publish/` et `publish - Shortcut.lnk` ont disparu de la liste des fichiers non suivis ; les 10 fichiers modifiés par l'utilisateur sont toujours listés `M`, intacts.

- [ ] **Step 7: Commit**

```bash
git add .gitignore docs/superpowers/
git commit -m "docs(recruitment): design corrige + ignore des artefacts de publication

Corrige trois points releves a la relecture: la porte de couverture ne
borne pas mathematiquement l'erreur, l'axe d'exposition des gardiennes
melangeait volume et performance, et l'etiquetage doit dependre du signe
de l'axe dominant.

Co-Authored-By: Claude Opus 5 <noreply@anthropic.com>"
```

---

## Task 1 : Modèles et contrats de données

**Files:**
- Create: `Models/Recruitment/RecruitmentModels.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentModelsTests.cs`

**Interfaces:**
- Consumes: `PlayerGlobalStatsDto`, `PlayerOffenseStatsDto`, `PlayerDefenseStatsDto`, `PlayerSanctionStatsDto`, `PlayerGoalkeeperStatsDto` de `Models/Contracts/ApiContracts.cs`.
- Produces :

```csharp
namespace HandWStat.Models.Recruitment;

public enum NormalizationMode { Per60, PerMatch }
public enum EligibilityPreset { Large, Strict }
public enum RecruitmentPopulation { Field, Goalkeeper }

public sealed record RecruitmentSourceRow(
    PlayerGlobalStatsDto Global,
    PlayerOffenseStatsDto? Offense,
    PlayerDefenseStatsDto? Defense,
    PlayerSanctionStatsDto? Sanctions,
    PlayerGoalkeeperStatsDto? Goalkeeper);

public sealed record FeatureDefinition(
    string Code,
    string Label,
    bool IsRate,
    bool LowerIsBetter,
    Func<RecruitmentSourceRow, NormalizationMode, double?> Extract);

public sealed record FeatureVector(int PlayerId, double?[] Raw, int ImputedCount);
// Raw porte TOUTES les features de la population — 17 pour le champ, 9 pour les
// gardiennes — dans l'ordre `FieldClustered` puis `FieldDisplayOnly`. Les deux
// features d'affichage (`TOTAL_GOALS`, `SHOT_RATE`) sont présentes parce que le
// score de compatibilité les pondère (0.25 et 0.15 sur 0.90, soit 44 % du poids),
// alors que le clustering les ignore (§6.5 de la spec). `StandardScaler.Fit` ne
// reçoit que les codes clusterisés et n'en standardise que ceux-là.
public sealed record EligibilityResult(bool IsEligible, string? Reason);
public sealed record ScaledMatrix(double[][] Values, double[] Means, double[] StdDevs, IReadOnlyList<string> FeatureCodes);
public sealed record ClusterAssignment(int[] Labels, double[][] Centroids, double Inertia);
public sealed record KCandidate(int K, double Silhouette, string? RejectionReason);
public sealed record KSelection(int? K, double Silhouette, IReadOnlyList<KCandidate> Trace);
public sealed record ClusterProfile(
    int ClusterId, string Name, int Size,
    double[] CentroidZ,
    IReadOnlyDictionary<string, double> AxisScores,
    IReadOnlyList<int> RepresentativePlayerIds);
public sealed record Neighbor(int PlayerId, double Similarity);
public sealed record ScoreBreakdown(int PlayerId, double Score, IReadOnlyDictionary<string, double> Contributions);

public sealed record RecruitmentCohort(
    RecruitmentPopulation Population,
    NormalizationMode Mode,
    EligibilityPreset Preset,
    IReadOnlyList<FeatureVector> Eligible,
    IReadOnlyList<(int PlayerId, string Reason)> Excluded,
    double TimeCoverage);

public sealed record RecruitmentModel(
    RecruitmentCohort Cohort,
    ScaledMatrix Scaled,
    KSelection KSelection,
    IReadOnlyList<ClusterProfile> Profiles,
    int[] ClusterOfRow);
```

`RecruitmentModel.Profiles` est vide quand `KSelection.K is null` — c'est le cas « aucun clustering valide », qui n'empêche pas la similarité.

- [ ] **Step 1: Écrire le test qui échoue**

```csharp
[Fact]
public void RecruitmentModel_WithoutValidClustering_HasNoProfilesButKeepsScaledMatrix()
{
    var model = RecruitmentTestData.ModelWithoutClustering(rowCount: 12);
    Assert.Null(model.KSelection.K);
    Assert.Empty(model.Profiles);
    Assert.Equal(12, model.Scaled.Values.Length);
}
```

- [ ] **Step 2: Lancer le test pour vérifier qu'il échoue**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~RecruitmentModelsTests"`
Expected: FAIL à la compilation, `RecruitmentModel` introuvable.

- [ ] **Step 3: Créer les records ci-dessus dans `Models/Recruitment/RecruitmentModels.cs`**

Créer aussi `HandWStat.Tests/Unit/RecruitmentTestData.cs` avec les fabriques partagées utilisées par toutes les tâches suivantes : `Global(...)`, `Offense(...)`, `Defense(...)`, `Sanctions(...)`, `Goalkeeper(...)`, `Row(...)`, `ModelWithoutClustering(...)`.

- [ ] **Step 4: Déclarer les deux nouveaux fichiers source dans `HandWStat.Tests.csproj`**

Ajouter un `<Compile Include="..\Models\Recruitment\RecruitmentModels.cs" />` sur le modèle des entrées existantes.

- [ ] **Step 5: Lancer le test pour vérifier qu'il passe**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~RecruitmentModelsTests"`
Expected: PASS

- [ ] **Step 6: Commit**

```bash
git add Models/Recruitment/RecruitmentModels.cs HandWStat.Tests/Unit/RecruitmentModelsTests.cs HandWStat.Tests/Unit/RecruitmentTestData.cs HandWStat.Tests/HandWStat.Tests.csproj
git commit -m "feat(recruitment): contrats de donnees du moteur de recrutement

Co-Authored-By: Claude Opus 5 <noreply@anthropic.com>"
```

---

## Task 2 : Extraction des features et éligibilité

Le cœur de la correction métier : c'est ici que chaque feature du mémoire est reliée à un champ API réel, dans les deux modes de normalisation.

**Files:**
- Create: `Services/Recruitment/RecruitmentFeatureSet.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentFeatureSetTests.cs`

**Interfaces:**
- Consumes: Tâche 1.
- Produces:

```csharp
public static class RecruitmentFeatureSet
{
    public static IReadOnlyList<FeatureDefinition> FieldClustered { get; }      // 15, §7.3
    public static IReadOnlyList<FeatureDefinition> FieldDisplayOnly { get; }    // 2, §7.3
    public static IReadOnlyList<FeatureDefinition> GoalkeeperClustered { get; } // 9, §7.4

    /// Toutes les features de la population, clusterisées puis affichage seul :
    /// 17 pour Field, 9 pour Goalkeeper. C'est l'ordre des colonnes de FeatureVector.Raw.
    public static IReadOnlyList<FeatureDefinition> All(RecruitmentPopulation population);

    /// Les seules features qui entrent dans les distances : 15 pour Field, 9 pour Goalkeeper.
    public static IReadOnlyList<FeatureDefinition> Clustered(RecruitmentPopulation population);

    public static double? NormalizeCount(double count, RecruitmentSourceRow row, NormalizationMode mode);
    public static double? NormalizeRate(double apiRate);
    public static EligibilityResult Evaluate(RecruitmentSourceRow row, NormalizationMode mode, EligibilityPreset preset);
    public static double TimeCoverage(RecruitmentSourceRow row);
}
```

`NormalizeCount` : mode `Per60` → `null` si `PlayingTimeMinutes <= 0`, sinon `count / PlayingTimeMinutes * 60`. Mode `PerMatch` → `null` si `MatchesPlayed <= 0`, sinon `count / MatchesPlayed`.
`NormalizeRate` : ramène à 0-100 — une valeur dans `[0, 1]` est multipliée par 100, une valeur au-delà est laissée telle quelle. `null` si négative.
`TimeCoverage` : `MatchesWithPlayingTime / MatchesPlayed`, `0` si `MatchesPlayed <= 0`.

Codes de features, à utiliser verbatim comme clés partout ensuite : `GOALS_IN_PLAY`, `GOALS_7M`, `ASSISTS`, `TURNOVERS`, `INTERCEPTIONS`, `SANCTIONS_CONCEDED`, `OPEN_PLAY_RATE`, `PENALTY_RATE`, `ASSIST_TURNOVER_RATIO`, `MISSED_SHOTS`, `MISSED_7M`, `BLOCKS`, `NEUTRALISATIONS`, `FOULS_PROVOKED`, `PENALTIES_CONCEDED` (clusterisées) ; `TOTAL_GOALS`, `SHOT_RATE` (affichage seul) ; `GK_SAVES`, `GK_PENALTY_SAVES`, `GK_SHOTS_FACED`, `GK_GOALS_CONCEDED`, `GK_PENALTY_GOALS_CONCEDED`, `GK_SAVE_RATE`, `GK_PENALTY_SAVE_RATE`, `GK_BALL_LOSSES`, `GK_RELAUNCH_ASSISTS`.

- [ ] **Step 1: Écrire les tests qui échouent — mapping de chaque feature**

Un `[Fact]` par ligne des tableaux §7.3 et §7.4 du design, sur un `RecruitmentSourceRow` fabriqué à valeurs distinctes pour que toute permutation de champ soit détectée. Plus :

```csharp
[Fact] public void FieldClustered_HasExactly15Features()
[Fact] public void FieldClustered_ExcludesTotalGoalsAndShotRate()   // §6.5
[Fact] public void All_Field_HasExactly17Features()
[Fact] public void All_Field_OrdersClusteredBeforeDisplayOnly()
[Fact] public void GoalkeeperClustered_HasExactly9Features()
[Fact] public void All_Goalkeeper_EqualsGoalkeeperClustered()
[Theory] // (0.75 → 75), (56.1 → 56.1), (1.0 → 100), (0 → 0)
public void RateFeatures_AreNormalizedTo0To100(double api, double expected)
[Fact] public void NormalizeCount_Per60_ZeroPlayingTime_ReturnsNull()
[Fact] public void NormalizeCount_PerMatch_UsesMatchesPlayed()
[Fact] public void RateFeatures_AreIdenticalInBothModes()
[Fact] public void AssistTurnoverRatio_ZeroTurnovers_ReturnsNull()  // CAT-05
[Fact] public void FoulsProvoked_UsesDefensePassageForceOnly()       // jamais cumulé avec v2
[Fact] public void FeatureVector_ImputedCount_CountsNullFeatures()   // §7.3, affiché en Tâche 13
```

Éligibilité :

```csharp
[Theory]
[InlineData(NormalizationMode.Per60, EligibilityPreset.Large,  119, 5, 5, false)]
[InlineData(NormalizationMode.Per60, EligibilityPreset.Large,  120, 5, 5, true)]
[InlineData(NormalizationMode.Per60, EligibilityPreset.Strict, 299, 10, 10, false)]
[InlineData(NormalizationMode.PerMatch, EligibilityPreset.Large, 0, 0, 5, true)]
public void Evaluate_AppliesPresetThresholds(...)

[Fact] public void Evaluate_Per60_CoverageBelow90Percent_IsExcluded()        // 20 joués / 5 chronométrés
[Fact] public void Evaluate_PerMatch_CoverageIsIgnored()                      // la même joueuse est retenue
[Fact] public void Evaluate_Per60_SentinelMinutes_IsExcluded()                // 13 h → > 90 min/match
[Fact] public void Evaluate_PerMatch_SentinelMinutes_IsRetained()
[Fact] public void Evaluate_ExcludedResult_CarriesReason()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~RecruitmentFeatureSetTests"`
Expected: FAIL à la compilation.

- [ ] **Step 3: Implémenter `RecruitmentFeatureSet`**

Réutiliser `AnalyticsCalculationService.ComputeOpenPlaySuccessRate` pour `OPEN_PLAY_RATE` et `ComputeAssistTurnoverRatio` pour `ASSIST_TURNOVER_RATIO` plutôt que de réécrire ces formules.

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~RecruitmentFeatureSetTests"`
Expected: PASS

- [ ] **Step 5: Produire la matrice de correspondance**

Create: `docs/recruitment/FEATURE_MATRIX.md` — une ligne par feature : code, libellé, DTO source, champ, unité, transformation, gestion du `null`, test associé. Générée depuis le code écrit, pas depuis le design.

- [ ] **Step 6: Commit**

```bash
git add Services/Recruitment/RecruitmentFeatureSet.cs HandWStat.Tests/Unit/RecruitmentFeatureSetTests.cs HandWStat.Tests/HandWStat.Tests.csproj docs/recruitment/FEATURE_MATRIX.md
git commit -m "feat(recruitment): extraction des features et regles d'eligibilite

Co-Authored-By: Claude Opus 5 <noreply@anthropic.com>"
```

---

## Task 3 : StandardScaler

**Files:**
- Create: `Services/Recruitment/StandardScaler.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentStandardScalerTests.cs`

**Interfaces:**
- Produces:

```csharp
public static class StandardScaler
{
    public static ScaledMatrix Fit(
        IReadOnlyList<FeatureVector> rows,
        IReadOnlyList<string> featureCodes,
        RecruitmentPopulation population);

    public static double[] Transform(
        double?[] raw,
        ScaledMatrix fitted,
        RecruitmentPopulation population);
}
```

`population` est obligatoire parce que les deux populations ont des layouts de colonnes
**incompatibles** : les features de champ occupent les indices 0..16 de `FeatureVector.Raw`,
celles des gardiennes 0..8. Résoudre un code sans connaître la population permet une lecture
de colonne silencieusement fausse quand l'indice résolu tombe dans [0, 8]. Les indices sont
donc résolus contre `RecruitmentFeatureSet.All(population)` seulement.

Moyenne et écart-type calculés **sur les valeurs non nulles seulement**. Écart-type nul, colonne entièrement nulle, ou moins de 2 valeurs non nulles → colonne entière à `0`. Une valeur `null` devient `0` après standardisation, soit la moyenne de la cohorte (§7.3). Écart-type de population, pas d'échantillon.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void Fit_CentersAndScalesColumn()
[Fact] public void Fit_ConstantColumn_ProducesZeros()
[Fact] public void Fit_AllNullColumn_ProducesZeros()
[Fact] public void Fit_SingleNonNullValue_ProducesZeros()
[Fact] public void Fit_NullValue_BecomesZeroNotColumnMinimum()
[Fact] public void Fit_IgnoresNullsWhenComputingMean()
[Fact] public void Fit_NeverProducesNaNOrInfinity()
[Fact] public void Transform_UnseenRow_UsesFittedMeansAndStdDevs()
[Fact] public void Fit_SingleRowCohort_DoesNotThrow()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~RecruitmentStandardScalerTests"`
Expected: FAIL

- [ ] **Step 3: Implémenter `StandardScaler`**

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 4 : K-Means++ déterministe

**Files:**
- Create: `Services/Recruitment/KMeansClusterer.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentKMeansTests.cs`

**Interfaces:**
- Produces:

```csharp
public static class KMeansClusterer
{
    public const int Seed = 42;
    public static ClusterAssignment Fit(double[][] x, int k, int nInit = 10, int maxIter = 300, double tol = 1e-6);
}
```

Le déterminisme ne vient pas que de la graine : il faut aussi que le résultat ne dépende pas de l'ordre des lignes. Pour cela, `Fit` trie les lignes par leur vecteur (ordre lexicographique) **avant** l'initialisation, calcule, puis remappe les labels vers l'ordre d'entrée. Les égalités d'affectation (deux centroïdes à distance identique) vont au centroïde d'indice le plus bas. Un cluster devenu vide est réinitialisé sur le point le plus éloigné de son centroïde, de façon déterministe.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void Fit_SameInput_ProducesIdenticalPartitionAcrossRuns()
[Fact] public void Fit_IsInvariantToRowOrder()               // Review Focus 1
[Fact] public void Fit_SeparatedBlobs_RecoversThem()
[Fact] public void Fit_IdenticalRows_DoesNotThrow()
[Fact] public void Fit_EmptyClusterDuringIteration_IsReseededDeterministically()
[Fact] public void Fit_TiedAssignment_GoesToLowestCentroidIndex()
[Fact] public void Fit_KEqualsRowCount_EachRowIsItsOwnCluster()
[Fact] public void Fit_ReturnsLowestInertiaAcrossInits()
[Fact] public void Fit_NeverProducesNaNCentroid()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter `KMeansClusterer`**

Initialisation k-means++ : premier centre tiré avec `new Random(Seed)` sur les lignes triées, centres suivants tirés proportionnellement au carré de la distance au centre le plus proche. Une instance de `Random` par relance, graine `Seed + indexDeRelance`, pour que les 10 relances diffèrent tout en restant reproductibles.

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 5 : Sélection de k par silhouette

**Files:**
- Create: `Services/Recruitment/SilhouetteSelector.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentSilhouetteTests.cs`

**Interfaces:**
- Consumes: `KMeansClusterer.Fit` (Tâche 4).
- Produces:

```csharp
public static class SilhouetteSelector
{
    public const int MinK = 3;
    public const int MaxK = 8;
    public const int MinClusterMembers = 3;
    public const double MinClusterShare = 0.03;

    public static double MeanSilhouette(double[][] x, int[] labels);
    public static KSelection SelectK(double[][] x);
}
```

`SelectK` balaie `MinK..MaxK` en s'arrêtant à `min(MaxK, rowCount - 1)`, rejette tout k dont un cluster a moins de `MinClusterMembers` membres **ou** moins de `MinClusterShare` de la cohorte, et retient la silhouette maximale parmi les k acceptés — à égalité le plus petit k. Si aucun k n'est accepté, `K is null` et `Trace` porte le motif de rejet de chaque k. **Le garde-fou n'est jamais levé.**

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void MeanSilhouette_TwoWellSeparatedBlobs_IsNearOne()
[Fact] public void MeanSilhouette_SingletonCluster_ContributesZero()
[Fact] public void SelectK_PrefersHighestSilhouette()
[Fact] public void SelectK_TiedSilhouette_PrefersSmallerK()
[Fact] public void SelectK_RejectsKProducingClusterOfTwo()
[Fact] public void SelectK_RejectsKProducingClusterBelowThreePercent()
[Fact] public void SelectK_AllKRejected_ReturnsNullKAndPopulatedTrace()
[Fact] public void SelectK_IsInvariantToRowOrder()           // Review Focus 1
[Fact] public void SelectK_CohortSmallerThanMinK_ReturnsNullK()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter `SilhouetteSelector`**

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 6 : Similarité KNN cosinus

**Files:**
- Create: `Services/Recruitment/KnnIndex.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentKnnTests.cs`

**Interfaces:**
- Produces:

```csharp
public static class KnnIndex
{
    public static double? Similarity(double[] a, double[] b);
    public static IReadOnlyList<Neighbor> Nearest(
        double[] target,
        IReadOnlyList<(int PlayerId, double[] Vector)> candidates,
        int topN);
}
```

`Similarity` renvoie `(1 - cosineDistance / 2) * 100`, borné `[0, 100]`. **`null`** — et non `100` — quand l'un des deux vecteurs est de norme nulle, parce que la distance est alors indéfinie : une joueuse exactement moyenne sur toutes les features ne ressemble pas parfaitement à tout le monde. `Nearest` écarte les candidates de similarité `null`, trie par similarité décroissante puis par `PlayerId` croissant pour que les égalités soient stables, et ne renvoie jamais la joueuse de référence.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void Similarity_IdenticalVectors_Is100()
[Fact] public void Similarity_OppositeVectors_IsZeroNotNegative()   // régression du notebook
[Fact] public void Similarity_OrthogonalVectors_Is50()
[Fact] public void Similarity_ZeroNormVector_ReturnsNull()
[Fact] public void Similarity_NeverReturnsNaNOrInfinity()
[Fact] public void Similarity_StaysWithinZeroToHundred_OnRandomStandardizedVectors()
[Fact] public void Nearest_ExcludesTargetItself()
[Fact] public void Nearest_TiedSimilarity_OrdersByPlayerIdAscending()
[Fact] public void Nearest_FewerCandidatesThanTopN_ReturnsAllAvailable()
[Fact] public void Nearest_AllCandidatesUndefined_ReturnsEmpty()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter `KnnIndex`**

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 7 : Étiquetage des profils et ordre canonique

**Files:**
- Create: `Services/Recruitment/ClusterLabeler.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentClusterLabelerTests.cs`

**Interfaces:**
- Consumes: codes de features de la Tâche 2.
- Produces:

```csharp
public static class ClusterLabeler
{
    public const double DominanceThreshold = 0.5;
    public static IReadOnlyList<string> AxisNames(RecruitmentPopulation population);
    public static IReadOnlyDictionary<string, double> ComputeAxes(
        double[] centroidZ, IReadOnlyList<string> featureCodes, RecruitmentPopulation population);
    public static string Label(IReadOnlyDictionary<string, double> axes, RecruitmentPopulation population);
    public static int[] CanonicalOrder(
        double[][] centroidsZ, int[] sizes,
        IReadOnlyList<string> featureCodes, RecruitmentPopulation population);
}
```

Chaque axe est la **moyenne** des z de ses features, les features « inversées » comptant avec un signe négatif.

Axes joueuses de champ (§7.5) :

| Axe | Features |
|---|---|
| `OFFENSIVE_VOLUME` | `GOALS_IN_PLAY`, `GOALS_7M` |
| `CREATION` | `ASSISTS`, `ASSIST_TURNOVER_RATIO` |
| `SHOT_EFFICIENCY` | `OPEN_PLAY_RATE`, `PENALTY_RATE` |
| `BALL_SECURITY` | `TURNOVERS`, `MISSED_SHOTS`, `MISSED_7M` (inversées) |
| `DEFENSIVE_VOLUME` | `INTERCEPTIONS`, `BLOCKS`, `NEUTRALISATIONS`, `FOULS_PROVOKED` |
| `DISCIPLINE` | `SANCTIONS_CONCEDED`, `PENALTIES_CONCEDED` (inversées) |

Axes gardiennes (Tâche 0, Step 2) :

| Axe | Features |
|---|---|
| `GK_SHOT_STOPPING` | `GK_SAVES`, `GK_SAVE_RATE` |
| `GK_PENALTY_SPECIALTY` | `GK_PENALTY_SAVES`, `GK_PENALTY_SAVE_RATE` |
| `GK_EXPOSURE` | `GK_SHOTS_FACED` |
| `GK_TIGHTNESS` | `GK_GOALS_CONCEDED`, `GK_PENALTY_GOALS_CONCEDED` (inversées) |
| `GK_RELAUNCH` | `GK_RELAUNCH_ASSISTS`, `GK_BALL_LOSSES` (inversée) |

`Label` prend l'axe de `|z|` maximal. Si tous les axes sont sous `DominanceThreshold`, le nom est « Profil médian ». `GK_EXPOSURE` est **neutre** : il ne nomme jamais seul un profil, il n'est retenu comme axe dominant que si aucun autre axe n'atteint le seuil, et donne alors « Gardienne très sollicitée » ou « Gardienne peu sollicitée ». Table de noms par (axe, signe) :

| Axe dominant | z > 0 | z < 0 |
|---|---|---|
| `OFFENSIVE_VOLUME` | Scoreuse | Faible volume offensif |
| `CREATION` | Créatrice | Peu créatrice |
| `SHOT_EFFICIENCY` | Finisseuse efficace | Finition fragile |
| `BALL_SECURITY` | Joueuse sûre | Joueuse déchet |
| `DEFENSIVE_VOLUME` | Spécialiste défense | Apport défensif limité |
| `DISCIPLINE` | Joueuse disciplinée | Joueuse sanctionnée |
| `GK_SHOT_STOPPING` | Mur | Gardienne en difficulté |
| `GK_PENALTY_SPECIALTY` | Spécialiste 7m | Vulnérable sur 7m |
| `GK_TIGHTNESS` | Gardienne étanche | Gardienne perméable |
| `GK_RELAUNCH` | Relanceuse | Relance limitée |
| `GK_EXPOSURE` | Gardienne très sollicitée | Gardienne peu sollicitée |

Quand un **second** axe dépasse le seuil, le nom est affiné par concaténation : `"{nomPrincipal} · {qualificatifSecondaire}"`, le qualificatif secondaire étant la même table. Exemple : `OFFENSIVE_VOLUME +` dominant et `BALL_SECURITY +` second → « Scoreuse · joueuse sûre ».

`CanonicalOrder` renvoie la permutation des indices de clusters : champ, par somme décroissante des z de `GOALS_IN_PLAY`, `GOALS_7M`, `ASSISTS`, `OPEN_PLAY_RATE` ; gardiennes, par z décroissant de `GK_SAVE_RATE`. Égalité départagée par taille décroissante, puis par indice d'origine croissant pour que l'ordre soit **total** et donc reproductible.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void ComputeAxes_UsesMeanNotSum()
[Fact] public void ComputeAxes_InvertedFeaturesCountNegatively()
[Fact] public void ComputeAxes_Goalkeeper_ExposureIsShotsFacedOnly()
[Theory] // une ligne par couple (axe, signe) de la table
public void Label_MapsDominantAxisAndSign(string axis, double z, string expected)
[Fact] public void Label_AllAxesBelowThreshold_IsProfilMedian()
[Fact] public void Label_NegativeDominantAxis_NeverNamesMur()          // Review Focus 2
[Fact] public void Label_NegativeShotStopping_IsGardienneEnDifficulte()
[Fact] public void Label_ExposureDominant_OnlyWhenNoOtherAxisQualifies()
[Fact] public void Label_SecondAxisAboveThreshold_IsAppendedAsQualifier()
[Fact] public void CanonicalOrder_SortsFieldByOffensiveProduction()
[Fact] public void CanonicalOrder_SortsGoalkeepersBySaveRate()
[Fact] public void CanonicalOrder_IdenticalCentroids_IsTotalAndStable()
[Fact] public void CanonicalOrder_IsInvariantToInputClusterNumbering()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter `ClusterLabeler`**

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 8 : Score de compatibilité

**Files:**
- Create: `Services/Recruitment/RecruitmentScoring.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentScoringTests.cs`

**Interfaces:**
- Produces:

```csharp
public static class RecruitmentScoring
{
    public static IReadOnlyDictionary<string, double> DefaultFieldWeights { get; }
    public static IReadOnlyDictionary<string, double> DefaultGoalkeeperWeights { get; }
    public static IReadOnlyDictionary<string, double> Normalize(IReadOnlyDictionary<string, double> rawWeights);
    public static IReadOnlyList<ScoreBreakdown> Score(
        IReadOnlyList<FeatureVector> cohort,
        IReadOnlyList<FeatureDefinition> features,
        IReadOnlyDictionary<string, double> normalizedWeights);
}
```

Poids bruts du notebook 05, après retrait des deux features indisponibles (§7.6) — somme 0,90, renormalisée à 1 :

| Code | Poids brut | Inversée |
|---|---|---|
| `TOTAL_GOALS` | 0.25 | non |
| `ASSISTS` | 0.15 | non |
| `SHOT_RATE` | 0.15 | non |
| `INTERCEPTIONS` | 0.10 | non |
| `NEUTRALISATIONS` | 0.10 | non |
| `BLOCKS` | 0.05 | non |
| `TURNOVERS` | 0.05 | oui |
| `MISSED_SHOTS` | 0.03 | oui |
| `SANCTIONS_CONCEDED` | 0.02 | oui |

Gardiennes, préréglage expérimental validé par l'utilisateur, **pas un résultat du mémoire** : `GK_SAVE_RATE` 0.35, `GK_SAVES` 0.20, `GK_PENALTY_SAVE_RATE` 0.20, `GK_RELAUNCH_ASSISTS` 0.10, `GK_GOALS_CONCEDED` 0.10 inversée, `GK_BALL_LOSSES` 0.05 inversée.

Les features à sens défavorable sont inversées **avant** le min-max — tous les poids sont donc positifs et le score est strictement dans `[0, 100]`. Min-max calculé sur la **cohorte éligible entière**, jamais sur le sous-ensemble filtré. `null` imputé à la **médiane** de la cohorte avant le min-max. Colonne constante → contribution de `0.5 × poids` pour toute la cohorte, pas de division par zéro. Somme des poids nulle → tous les scores à `0` et aucune exception.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void DefaultFieldWeights_RawSumIs090()
[Fact] public void Normalize_SumsToOne()
[Fact] public void Normalize_AllZeroWeights_DoesNotThrow()
[Fact] public void Normalize_NegativeWeight_IsRejected()      // l'inversion se déclare sur la feature
[Fact] public void Score_BestPossiblePlayer_Is100()
[Fact] public void Score_WorstPossiblePlayer_IsZero()
[Fact] public void Score_StaysWithinZeroToHundred_OnRandomCohort()
[Fact] public void Score_InvertedFeature_HigherRawValueLowersScore()
[Fact] public void Score_IsUnchangedWhenCohortIsFilteredAndRestored()   // §7.6
[Fact] public void Score_ConstantColumn_ContributesHalfOfItsWeight()
[Fact] public void Score_NullFeature_IsImputedToMedianNotZero()
[Fact] public void Score_ContributionsSumToScore()
[Fact] public void Score_NeverProducesNaN()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter `RecruitmentScoring`**

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 9 : Orchestration, cache et intégration API

**Files:**
- Create: `Services/Recruitment/RecruitmentModelService.cs`
- Modify: `MauiProgram.cs`
- Modify: `HandWStat.Tests/HandWStat.Tests.csproj`
- Test: `HandWStat.Tests/Unit/RecruitmentModelServiceTests.cs`

**Interfaces:**
- Consumes: Tâches 2 à 8 ; `StatsApiClient.GetPlayersAsync`, `StatsApiClient.ComparePlayersAsync` ; `AnalysisScopeService`.
- Produces:

```csharp
public sealed class RecruitmentModelService : IDisposable
{
    public RecruitmentModelService(StatsApiClient statsApiClient, AnalysisScopeService scopeService);

    public Task<RecruitmentModel> GetModelAsync(
        RecruitmentPopulation population,
        NormalizationMode mode,
        EligibilityPreset preset,
        CancellationToken cancellationToken);

    public Task<IReadOnlyList<RecruitmentSourceRow>> GetRawAsync(CancellationToken cancellationToken);
}
```

Trois niveaux de cache, pour que les bascules d'UI ne refassent pas de réseau :

| Niveau | Clé | Invalidé par |
|---|---|---|
| Lignes brutes | `CompetitionId` + `Season` + `Day` | `AnalysisScopeService.Changed` sur l'un de ces trois champs |
| Vecteurs de features | brut + `Population` + `Mode` + `Preset` | invalidation du brut |
| Modèle entraîné | identique au niveau features | invalidation des features |

`TeamId` n'entre dans **aucune** clé : changer d'équipe ne déclenche ni appel ni entraînement. Changer de mode ou de préréglage recalcule les features depuis le cache brut, sans réseau.

Les deux appels sont séquentiels (② a besoin des IDs de ①) et suivent le pattern de [TeamOfTheDayService.cs:104-130](../../../Services/TeamOfTheDayService.cs#L104-L130). Un jeton de génération monotone écarte les réponses obsolètes. `SemaphoreSlim` par clé pour qu'un double déclenchement ne provoque qu'un seul chargement. `Dispose` désabonne de `Changed`.

L'entraînement — `StandardScaler.Fit`, `SelectK` sur `k = 3..8`, puis `KMeansClusterer.Fit` final — tourne via `Task.Run` pour ne pas bloquer le fil d'interface, le résultat étant réappliqué sur le fil appelant. Le benchmark du Step 5 dit si cette précaution est nécessaire ou simplement prudente.

- [ ] **Step 1: Écrire les tests qui échouent**

Utiliser le `HttpMessageHandler` de test de `ApiTestHelpers.cs`, déjà en place dans le projet.

```csharp
[Fact] public void RecruitmentModelService_NominalLoad_IssuesExactlyTwoHttpCalls()
[Fact] public void RecruitmentModelService_SecondCallSameScope_IssuesNoHttpCall()
[Fact] public void RecruitmentModelService_ModeChange_ReusesRawCacheAndIssuesNoHttpCall()
[Fact] public void RecruitmentModelService_PresetChange_IssuesNoHttpCall()
[Fact] public void RecruitmentModelService_TeamChange_IssuesNoHttpCallAndDoesNotRetrain()
[Fact] public void RecruitmentModelService_ScopeChange_InvalidatesAllThreeCaches()
[Fact] public void RecruitmentModelService_ComparePlayers_ReceivesEveryPlayerId()
[Fact] public void GetModelAsync_StaleResponse_IsDiscarded()            // Review Focus 4
[Fact] public void GetModelAsync_ConcurrentCallers_ShareOneLoad()
[Fact] public void GetModelAsync_ApiError_PropagatesApiRequestException()
[Fact] public void GetModelAsync_Cancelled_ThrowsOperationCanceled()
[Fact] public void GetModelAsync_GoalkeepersAreSeparatedFromFieldPlayers()
[Fact] public void GetModelAsync_CohortBelow30_HasNullKAndNoProfiles()
[Fact] public void GetModelAsync_NeverCallsPerPlayerEndpoint()
[Fact] public void Dispose_UnsubscribesFromScopeChanged()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter `RecruitmentModelService` et l'enregistrer en DI**

Ajouter `builder.Services.AddSingleton<RecruitmentModelService>();` dans `MauiProgram.cs`, à côté de `StatsDashboardService`.

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Mesurer les performances réelles du moteur**

Create: `HandWStat.Tests/Unit/RecruitmentBenchmarkTests.cs` — un test chronométré sur cohortes synthétiques de 200, 500 et 800 joueuses, mesurant le coût complet `Fit` + `SelectK` sur `k = 3..8` + construction de l'index KNN. Le test consigne les durées et n'échoue qu'au-delà de 2 secondes pour 800 joueuses. Reporter les chiffres mesurés dans `docs/recruitment/BENCHMARKS.md` — ne pas recopier l'estimation « quelques millisecondes » du design sans l'avoir vérifiée.

- [ ] **Step 6: Commit**

---

## Task 10 : Page, navigation et en-tête commun

**Files:**
- Create: `Components/Pages/Recruitment.razor`
- Create: `Components/Pages/Recruitment.razor.cs`
- Create: `Components/Pages/Recruitment.razor.css`
- Create: `Components/Shared/RecruitmentCohortBar.razor`
- Modify: `Models/Navigation/AppNavigationCatalog.cs`
- Test: `HandWStat.Tests/Unit/RecruitmentNavigationTests.cs`

**Interfaces:**
- Consumes: Tâche 9.
- Produces: `RecruitmentBase` avec l'état partagé des trois sous-onglets — `Population`, `Mode`, `Preset`, `ActiveTab`, `Model`, `IsBusy`, `ErrorMessage`, et `HighlightTeamId` issu du scope global.

L'entrée de navigation, index `08`, route `/recruitment`, libellé `Scouting`, kicker `Talent`, description sans accents (§7.8). Gating par `AuthService.Session.IsAuthenticated` + `<AccessRequiredCard>` en tête de page, comme `PositionProfiles.razor:8-10`.

`RecruitmentCohortBar` affiche : scope courant, sélecteur Champ/Gardiennes, mode `/60` ou `/match`, préréglage Large/Strict, couverture temps, total de joueuses, éligibles, exclues, et un accès aux explications méthodologiques. Quand le mode `/60` donne moins de 30 éligibles alors que `/match` en donnerait au moins 30, la barre **propose** la bascule sans l'appliquer (§7.5).

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void AppNavigationCatalog_ContainsRecruitmentEntryAtIndex08()
[Fact] public void AppNavigationCatalog_RecruitmentDescription_HasNoAccentedCharacters()
[Fact] public void AppNavigationCatalog_AllHrefsAreUnique()
[Fact] public void AppNavigationCatalog_AllIndexesAreUnique()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Créer la page, le code-behind, le CSS, la barre de cohorte et l'entrée de navigation**

Le squelette porte le `tab-bar` des trois sous-onglets et les états de §8.5 du cahier des charges : chargement initial, chargement après changement de scope, erreur API, absence de données, temps de jeu insuffisant, cohorte trop petite, aucun clustering valide, session non authentifiée. Réutiliser `StateCard`, `PageLoader`, `AccessRequiredCard`.

- [ ] **Step 4: Compiler la cible Windows et lancer les tests**

Run: `dotnet build -f net10.0-windows10.0.19041.0` puis `dotnet test HandWStat.Tests`
Expected: build sans nouvel avertissement, tests PASS

- [ ] **Step 5: Commit**

---

## Task 11 : Sous-onglet Profils

**Files:**
- Create: `Components/Shared/RecruitmentClusterMap.razor`
- Create: `Components/Shared/RecruitmentClusterCard.razor`
- Modify: `Components/Pages/Recruitment.razor`, `Components/Pages/Recruitment.razor.cs`, `Components/Pages/Recruitment.razor.css`
- Test: `HandWStat.Tests/Unit/RecruitmentProfilesViewTests.cs`

**Interfaces:**
- Consumes: `RecruitmentModel` (Tâche 1), `ClusterLabeler` (Tâche 7).
- Produces:

```csharp
public static class RecruitmentPlotAxes
{
    public static (double X, double Y) Project(
        double[] vectorZ, IReadOnlyList<string> featureCodes, RecruitmentPopulation population);
    public static (string XLabel, string YLabel) AxisLabels(RecruitmentPopulation population);
}
```

Champ : X = `DEFENSIVE_VOLUME`, Y = `OFFENSIVE_VOLUME`. Gardiennes : X = `GK_EXPOSURE`, Y = `GK_SHOT_STOPPING` (§7.7). Jamais de composante PCA.

La couleur d'un profil est dérivée de son numéro canonique, donc stable pour un modèle donné. Chaque carte de cluster porte nom, effectif, centroïdes marquants, joueuses représentatives et les joueuses de l'équipe mise en évidence. Un clic sur un cluster filtre la population affichée ; un clic sur une joueuse ouvre son détail et propose de lancer la similarité.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void Project_Field_UsesDefensiveAndOffensiveAxes()
[Fact] public void Project_Goalkeeper_UsesExposureAndShotStopping()
[Fact] public void AxisLabels_DifferBetweenPopulations()
[Fact] public void ClusterColor_IsStableForSameCanonicalId()
[Fact] public void RepresentativePlayers_AreNearestToCentroid()
[Fact] public void ClusterCard_NeverShowsBareClusterNumber()
[Fact] public void ProfilesView_WithoutValidClustering_ShowsStateCard()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter la vue Profils**

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 12 : Sous-onglet Similarité

**Files:**
- Create: `Components/Shared/RecruitmentSimilarityPanel.razor`
- Modify: `Components/Pages/Recruitment.razor`, `Components/Pages/Recruitment.razor.cs`, `Components/Pages/Recruitment.razor.css`
- Test: `HandWStat.Tests/Unit/RecruitmentSimilarityViewTests.cs`

**Interfaces:**
- Consumes: `KnnIndex` (Tâche 6), `RecruitmentModel` (Tâche 1).
- Produces:

```csharp
public static class RecruitmentSimilarity
{
    public static IReadOnlyList<Neighbor> Search(
        RecruitmentModel model, int referencePlayerId,
        bool sameProfile, bool samePosition, bool excludeSameTeam, int topN);

    public static IReadOnlyList<(string FeatureCode, double Delta)> Differences(
        RecruitmentModel model, int referencePlayerId, int neighborPlayerId, int topN);
}
```

Quand `model.KSelection.K is null`, la similarité continue de fonctionner si la cohorte atteint 10 éligibles : seul le filtre `sameProfile` est désactivé, avec une explication à l'écran. Les trois meilleures candidates sont mises en avant, le reste est explorable. `Differences` renvoie les plus grands écarts de z, pour expliquer ressemblances et différences.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void Search_ExcludesReferencePlayer()
[Fact] public void Search_SameProfileFilter_KeepsOnlySameCluster()
[Fact] public void Search_WithoutValidClustering_IgnoresSameProfileFilter()
[Fact] public void Search_WithoutValidClustering_StillReturnsNeighbors()
[Fact] public void Search_ExcludeSameTeam_RemovesTeammates()
[Fact] public void Search_NeverCrossesFieldAndGoalkeeperPopulations()
[Fact] public void Search_CohortBelow10_ReturnsEmpty()
[Fact] public void Search_UnknownReferencePlayer_ReturnsEmpty()
[Fact] public void Differences_RanksByAbsoluteZGap()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter la vue Similarité**

Le pourcentage est libellé « indice de similarité statistique », jamais « probabilité de réussite ».

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 13 : Sous-onglet Recherche

**Files:**
- Create: `Components/Shared/RecruitmentSearchPanel.razor`
- Create: `Components/Shared/RecruitmentWeightEditor.razor`
- Modify: `Components/Pages/Recruitment.razor`, `Components/Pages/Recruitment.razor.cs`, `Components/Pages/Recruitment.razor.css`
- Test: `HandWStat.Tests/Unit/RecruitmentSearchViewTests.cs`

**Interfaces:**
- Consumes: `RecruitmentScoring` (Tâche 8), `RecruitmentModel` (Tâche 1).
- Produces:

```csharp
public sealed record RecruitmentSearchCriteria(
    string? PositionCode, int? MaxAge, int? ClusterId,
    IReadOnlyCollection<int>? TeamIds,
    IReadOnlyDictionary<string, double>? MinThresholds);

public static class RecruitmentSearch
{
    public static IReadOnlyList<ScoreBreakdown> Run(
        RecruitmentModel model,
        IReadOnlyList<ScoreBreakdown> cohortScores,
        RecruitmentSearchCriteria criteria,
        int topN);
}
```

`cohortScores` est calculé une fois sur la cohorte entière puis filtré, ce qui garantit l'invariance du §7.6. Les seuils saisis sont dans la même échelle que les features — 0-100 pour les taux, grâce à `NormalizeRate` de la Tâche 2. L'éditeur de pondérations permet la modification et la réinitialisation, pour les deux populations.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void Run_FiltersByPosition()
[Fact] public void Run_FiltersByMaxAge()
[Fact] public void Run_FiltersByCluster()
[Fact] public void Run_FiltersByTeamIds()
[Fact] public void Run_AppliesRateThresholdOnZeroToHundredScale()   // Review Focus 5
[Fact] public void Run_DoesNotRecomputeScoresWhenFiltersChange()
[Fact] public void Run_NoMatch_ReturnsEmpty()
[Fact] public void Run_OrdersByScoreDescendingThenPlayerId()
[Fact] public void WeightEditor_Reset_RestoresNotebookDefaults()
[Fact] public void Run_NeverExposesContractAvailabilityField()
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Expected: FAIL

- [ ] **Step 3: Implémenter la vue Recherche**

Afficher pour chaque candidate le score, le détail de ses contributions, les statistiques d'origine, les données manquantes et le niveau de couverture. Le score est libellé « score de compatibilité aux critères », jamais « mesure du talent ».

- [ ] **Step 4: Lancer les tests pour vérifier qu'ils passent**

Expected: PASS

- [ ] **Step 5: Commit**

---

## Task 14 : Validation visuelle, responsive et accessibilité

**Files:**
- Modify: `Components/Pages/Recruitment.razor.css`, et les composants des Tâches 11 à 13 selon les défauts constatés
- Create: `docs/recruitment/VISUAL_VALIDATION.md`

**Interfaces:**
- Consumes: Tâches 10 à 13.
- Produces: le rapport de validation visuelle et les captures.

- [ ] **Step 1: Lancer l'application réellement**

Démarrer la cible Windows, ou `HandWStat.Web.TestHost` si la cible MAUI ne démarre pas dans cet environnement. Dire explicitement laquelle a servi.

- [ ] **Step 2: Parcourir la matrice de vérification**

Les trois sous-onglets × {champ, gardiennes} × {`/60`, `/match`} × {cohorte bien chronométrée 2024-2025, cohorte faiblement chronométrée 2025-2026} × {avec et sans équipe sélectionnée}. Relever pour chaque passage les erreurs de console JavaScript et les échecs réseau 4xx/5xx.

- [ ] **Step 3: Contrôler le responsive**

Largeurs 375 px et bureau. Chercher activement les débordements horizontaux, les graphiques illisibles et les tableaux inutilisables sur mobile.

- [ ] **Step 4: Contrôler l'accessibilité**

Libellés de formulaire, contraste, ordre de tabulation, attributs ARIA, navigation au clavier sur le sélecteur de population, la bascule de mode et les trois sous-onglets.

- [ ] **Step 5: Simuler une erreur réseau et une absence de données**

Vérifier qu'aucun écran ne reste vide sans explication, et qu'un changement de scope ne laisse pas d'état obsolète affiché.

- [ ] **Step 6: Corriger les défauts relevés, puis relancer les tests**

Run: `dotnet test HandWStat.Tests`
Expected: PASS, sans régression sur les ~1165 tests préexistants

- [ ] **Step 7: Consigner le rapport et les captures, puis commit**

---

## Task 15 : Comparaison au référentiel Python

**Files:**
- Create: `HandWStat.Tests/Unit/RecruitmentPythonParityTests.cs`
- Create: `HandWStat.Tests/TestData/recruitment_parity_fixture.csv`
- Create: `docs/recruitment/PYTHON_PARITY.md`

**Interfaces:**
- Consumes: Tâches 3 à 8.

Les notebooks et le CSV de 201 joueuses sont extraits dans `C:\tmp\recrut_zip`. Comparer uniquement ce qui est réellement équivalent : la standardisation, les distances cosinus, l'inertie et la silhouette sur un jeu de features identique. Ne **pas** chercher l'égalité des partitions du mémoire, dont les features, l'imputation et l'éligibilité ont volontairement changé (§6.5, §7.3, §7.5).

- [ ] **Step 1: Figer une fixture commune**

Extraire du CSV un sous-ensemble de joueuses et les colonnes correspondant aux 15 features clusterisées, et le committer comme donnée de test.

- [ ] **Step 2: Produire les valeurs de référence avec scikit-learn**

Script jetable hors du dépôt, exécuté avec `python -I`, qui écrit les attendus : matrice standardisée, matrice de distances cosinus, inertie et silhouette pour `k = 3..8`.

- [ ] **Step 3: Écrire les tests de parité**

```csharp
[Fact] public void StandardScaler_MatchesSklearnStandardScaler()        // tolérance 1e-9
[Fact] public void CosineDistance_MatchesSklearnPairwiseDistances()     // tolérance 1e-9
[Fact] public void Inertia_MatchesSklearnKMeansInertia()                // même partition imposée
[Fact] public void MeanSilhouette_MatchesSklearnSilhouetteScore()       // tolérance 1e-6
```

- [ ] **Step 4: Lancer les tests et documenter les écarts**

Expected: PASS. Tout écart résiduel est expliqué dans `PYTHON_PARITY.md`, avec sa cause.

- [ ] **Step 5: Commit**

---

## Task 16 : Revue indépendante et rapport final

**Files:**
- Create: `docs/recruitment/FINAL_VALIDATION.md`
- Modify: selon les défauts confirmés

- [ ] **Step 1: Faire relire la branche par un relecteur indépendant**

Dispatcher l'agent `code-reviewer` sur le diff complet de la fonctionnalité, avec le design et ce plan en contexte, en lui demandant explicitement de chercher : les doubles comptages de statistiques, les `NaN` possibles, les sources de non-déterminisme, les N+1, les fuites d'abonnement et les écarts au design.

- [ ] **Step 2: Trier et corriger les constats**

- [ ] **Step 3: Vérifier la non-régression complète**

Run: `dotnet test HandWStat.Tests`
Expected: les ~1165 tests préexistants passent toujours ; consigner le compte avant et après.

- [ ] **Step 4: Vérifier que le travail préexistant de l'utilisateur est intact**

Run: `git diff --stat` sur les 10 fichiers listés dans les contraintes globales
Expected: les 369 insertions / 68 suppressions d'origine sont inchangées.

- [ ] **Step 5: Compiler les cibles réellement disponibles**

Déclarer précisément lesquelles ont été compilées et lesquelles n'ont pas pu l'être dans cet environnement. Ne jamais déclarer un build réussi sans l'avoir lancé.

- [ ] **Step 6: Rédiger le rapport final**

Les 13 points du §14 du cahier des charges, dont la décision `GO`, `GO WITH LIMITATIONS` ou `NO GO`.

- [ ] **Step 7: Commit**
