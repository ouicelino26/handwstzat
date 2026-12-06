# Filtres multi-sélection + filtre mois — Plan d'implémentation

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rendre les six dimensions de filtre (compétition, équipe, poste, saison, journée, mois) multi-sélection de bout en bout — base de données, API, client — avec un périmètre cumulé en un seul jeu de chiffres.

**Architecture:** Chaque paramètre scalaire existant est conservé et doublé d'un pluriel CSV. La fusion se fait en deux étages : `BuildOptions` (`StatsController`) remplit les champs pluriels depuis les deux formes, puis `StatsScopeNormalizer` (appelé par les trois constructeurs de requête) fusionne le scalaire résiduel, dédoublonne et normalise. En aval, plus aucun code ne lit de scalaire. Les clauses `=` deviennent des `IN (...)` via `.Contains()`, traduits en SQL par Pomelo avant matérialisation. Le mois, absent de la base, devient un `OR` de plages de dates contiguës pour rester sargable.

**Tech Stack:** .NET 10 (client MAUI Blazor, tests net10.0, xUnit), .NET 8 (API, tests net8.0, xUnit), EF Core + Pomelo MySQL 8.0.3, tests API sur EF InMemory.

**Spec:** `docs/superpowers/specs/2026-12-05-filtres-multi-selection-design.md`

## Global Constraints

- **Trois dépôts.** Core (`HandballManagerCore/HandballManagerCore/DTO/AnalyticsDtos.cs`), API (`HandballManagerAPI/`), client (`handwstzat/`). Branche dédiée dans chacun.
- **`HandballManagerAPI.sln` ne restaure pas** (MSB3202, chemin Core cassé). **Toujours cibler un `.csproj`**, jamais la solution.
- **Le client duplique les DTO** dans `Models/Contracts/ApiContracts.cs` — aucune `ProjectReference` vers Core. Toute modification de DTO est faite **deux fois**, à l'identique.
- **`HandWStat.Tests.csproj` est `Microsoft.NET.Sdk.Razor` et référence les sources du projet principal par lien.** Distinction vérifiée empiriquement le 2026-12-05 :
  - Un nouveau **fichier de test** placé sous `HandWStat.Tests/` (y compris `Unit/`) est ramassé **automatiquement** : `EnableDefaultCompileItems` n'est pas désactivé et les 95 `<Compile Include>` existants pointent tous vers l'extérieur (`..\`), ce qui ne supprime pas le glob par défaut. Ne pas ajouter de ligne pour eux — un include redondant provoquerait une erreur de fichier dupliqué.
  - Un nouveau **fichier source du projet principal** (`Models/`, `Services/`, `Components/`) est invisible aux tests tant qu'il n'a pas sa ligne `<Compile Include="..\chemin" Link="chemin" />`, et un nouveau `.razor` sa ligne `<RazorComponent Include=... />`. C'est le cas de `ChipFilterModel.cs` et `MultiChipFilter.razor` (Task 12).
- **Compatibilité ascendante obligatoire.** Un client qui envoie `teamId=5` doit obtenir exactement le résultat actuel.
- **Pas de nouvelle dépendance NuGet ou npm.**
- **Ne jamais normaliser la casse dans la clause SQL.** `AnalyticsInfrastructure.cs:1215-1216` documente que `Trim().ToUpper()` en a été retiré délibérément pour rester sargable. La normalisation se fait en amont, sur les valeurs du filtre.
- **Aucune écriture en base de production.** Lecture seule uniquement.
- **Commits par fichiers nommés.** Jamais `git add -A`. `git status` avant chaque commit — le working tree contient le chantier RecruitmentScoring d'un tiers, à ne pas toucher.

**Références de départ mesurées le 2026-12-05 :**
- Client : `dotnet test HandWStat.Tests/HandWStat.Tests.csproj` → **1479 passés, 0 échec**.
- API : `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj` → **380 passés, 5 échecs** (réparés en Task 2).

## Review Focus

Classes d'entrées que la spec implique sans qu'aucune tâche ne les exerce naturellement. Chaque ligne a son test rattaché à la tâche propriétaire.

1. **Scalaire et pluriel contradictoires** (`?teamId=1&teamIds=2,3`) — un vieux client et un neuf peuvent cohabiter dans un lien partagé. Attendu : union `[1,2,3]`, jamais un rejet ni un écrasement silencieux. → Task 3.
2. **CSV dégénéré** (`?seasons=,,%20,`, `?teamIds=abc,-1,0`, `?months=2026-13,xxx`) — Attendu : les entrées invalides sont ignorées et le périmètre se comporte comme si la dimension était absente, pas comme un périmètre vide. → Task 3 (ids, saisons), Task 4 (mois).
3. **Sélection devenue vide par cascade** — saison A cochée puis saison B qui n'a aucun mois commun avec les mois déjà cochés. Attendu : les mois hors périmètre sont désélectionnés et le résultat reste celui de la saison, pas un écran vide. → Task 11.
4. **Sélection très large** (les 14 équipes, les 10 mois) — Attendu : l'URL reste exploitable et le `IN (...)` ne dégénère pas. → Task 7 (longueur de query string), Task 14 (plan d'exécution réel).
5. **Matchs sans date sous filtre mois** — Attendu : ils sortent du périmètre et leur nombre est restitué à l'appelant pour affichage, afin que « tous les mois » qui ne redonne pas le total de la saison soit explicable. → Task 5 (API), Task 11 (client).

---

## Structure des fichiers

**Créés**
| Fichier | Responsabilité |
|---|---|
| `HandballManagerAPI/Analytics/MonthRangeResolver.cs` | Clés `YYYY-MM` → plages de dates contiguës. Fonction pure. |
| `HandballManagerAPI.Tests/MonthRangeResolverTests.cs` | Tests de la précédente. |
| `HandballManagerAPI.Tests/MultiScopeFilterTests.cs` | Filtrage multi-valeurs des trois constructeurs. |
| `HandballManagerAPI.Tests/MultiScopeEndpointTests.cs` | Surface HTTP + compatibilité ascendante. |
| `handwstzat/Components/Shared/MultiChipFilter.razor` | Composant de puces multi-sélection. |
| `handwstzat/Models/Analytics/ChipFilterModel.cs` | État et logique de sélection, testable hors rendu. |
| `handwstzat/HandWStat.Tests/Unit/MultiSelectFilterTests.cs` | Tests catalogues + modèle de puces + query string. |

**Modifiés**
| Fichier | Nature |
|---|---|
| `HandballManagerCore/.../DTO/AnalyticsDtos.cs` | Champs pluriels sur 3 types de requête |
| `HandballManagerAPI/Analytics/StatsScopeNormalizer.cs` | Fusion scalaire→liste |
| `HandballManagerAPI/Analytics/AnalyticsInfrastructure.cs` | 3 constructeurs de requête + fix filtre équipe |
| `HandballManagerAPI/Analytics/AnalyticsExportService.cs` | Filtres, libellés, `CloneOptions` lessive |
| `HandballManagerAPI/Analytics/PositionProfileService.cs` | Filtres + cohorte |
| `HandballManagerAPI/Analytics/CohortAnalyticsService.cs` | `CohortQuery` + périmètre de cohorte |
| `HandballManagerAPI/Analytics/AnalyticsService.cs` | `request.*` + `CloneOptions` |
| `HandballManagerAPI/Analytics/PlayerStatsService.cs` | `CloneOptions` |
| `HandballManagerAPI/Analytics/SpatialStatsService.cs` | `CloneOptions` |
| `HandballManagerAPI/Analytics/LeagueAnalyticsService.cs` | `CloneOptions` |
| `HandballManagerAPI/Controllers/StatsController.cs` | `BuildOptions` + 31 signatures |
| `handwstzat/Models/Contracts/ApiContracts.cs` | Copie des champs pluriels |
| `handwstzat/Services/Api/ApiQueryBuilder.cs` | `AddCsv(string)` + pluriels |
| `handwstzat/Services/AnalysisScopeService.cs` | Snapshot en listes |
| `handwstzat/Models/Analytics/FilterModels.cs` | `DashboardFilterState` en listes |
| `handwstzat/Models/Analytics/MatchFilterCatalog.cs` | `ApplyScope` + cascades |
| `handwstzat/Models/Analytics/ExportModels.cs` | `FromSnapshot` en listes |
| `handwstzat/Components/Pages/{Players,Teams,Matches,Compare,Dashboard,PositionProfiles,Export}.razor` | Bascule UI |
| `handwstzat/Components/Pages/Home.razor.cs`, `PositionProfiles.razor.cs` | Code-behind |
| `handwstzat/HandWStat.Tests/HandWStat.Tests.csproj` | Liens des nouveaux fichiers |

`SmartFilterCatalog` n'est **pas** modifié : il dérive ses options de la liste de matchs déjà filtrée et fonctionne tel quel en multi-sélection.

---

# Phase 0 — Préserver et réparer la base

### Task 1: Préserver le prototype de filtre mois

**Files:**
- Commit only: `handwstzat/Models/Analytics/MatchFilterCatalog.cs`, `Components/Pages/Players.razor`, `Components/Pages/Teams.razor`, `Components/Pages/Matches.razor`

**Interfaces:**
- Produces: une base git propre où `MatchFilterCatalog.GetMonths`, `ParseMonthKey` et les `<select>` mois de Players/Teams sont commités, donc visibles en diff pour les tâches suivantes.

- [ ] **Step 1: Vérifier l'état du working tree**

Run: `cd handwstzat && git status --short`
Expected: les 4 fichiers ci-dessus modifiés, plus le chantier RecruitmentScoring (`Services/Recruitment/`, `HandWStat.Tests/Unit/RecruitmentScoringTests.cs`, `wwwroot/app.css`, `*.razor.css`) qu'il ne faut **pas** inclure.

- [ ] **Step 2: Vérifier que la suite est verte avant de commiter**

Run: `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo`
Expected: `Passed: 1479, Failed: 0`

- [ ] **Step 3: Commit des 4 fichiers nommés**

```bash
git add Models/Analytics/MatchFilterCatalog.cs Components/Pages/Players.razor Components/Pages/Teams.razor Components/Pages/Matches.razor
git status
git commit -m "feat(filters): month filter prototype — GetMonths, ParseMonthKey, selects on Players/Teams

Preserves work-in-progress before the multi-selection rewrite touches these files."
```

- [ ] **Step 4: Confirmer que RecruitmentScoring est intact**

Run: `git status --short`
Expected: les fichiers RecruitmentScoring sont toujours listés comme modifiés/non suivis.

---

### Task 2: Rendre la suite API verte — deux causes distinctes

Les 5 échecs actuels préexistent au chantier (vérifié sur `master` comme sur les branches de feature) et se répartissent en **deux causes indépendantes**. Il faut une base verte avant de porter le filtre équipe en multi-valeurs, sinon chaque tâche suivante doit traîner « 2 échecs connus » — exactement la condition dans laquelle une vraie régression passe inaperçue.

**Cause A — bug de production, 3 tests.** Dans `BuildTimePlayersQuery`, le filtre équipe teste `team.Id` alors que la projection retombe sur `player.TeamId` via le `let resolvedTeamId` (ligne 1220). La jointure `timePlayer.TeamLabel equals team.Name` échoue dès que le libellé ne correspond pas exactement à un nom d'équipe : la ligne est alors comptée sans filtre et invisible avec filtre.
Tests : `B1_PlayingTimeTests.PlayingTime_TeamFilter_Works`, `StatsEndpointsTests.TeamStatsEndpoint_ReturnsPlayingTimeSummary`, `AnalyticsServicesTests.AnalyticsService_UsesPlayingTimeForTeamStats`.

**Cause B — défaut du harnais de test, 2 tests.** L'API sérialise `ZoneMetricMode` en chaîne, mais le `HttpClient` des tests appelle `GetFromJsonAsync` avec les options par défaut, sans `JsonStringEnumConverter` : `The JSON value could not be converted to HandballManagerCore.DTO.ZoneMetricMode. Path: $.zones[0].metricMode`. Le code de production n'est pas en cause.
Tests : `StatsEndpointsTests.MatchSpatialEndpoint_SupportsTeamFilter`, `StatsEndpointsTests.SpatialZonesEndpoint_ReturnsExpectedAndZeroFilledZones`.

**Files:**
- Modify: `HandballManagerAPI/Analytics/AnalyticsInfrastructure.cs:1228` (cause A)
- Modify: `HandballManagerAPI.Tests/TestInfrastructure.cs` (cause B — options JSON du client de test)

**Interfaces:**
- Produces: suite API verte (385/385), prérequis de toutes les tâches API suivantes.

- [ ] **Step 1: Constater les deux causes**

Run: `cd HandballManagerAPI && dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo`
Expected: `Passed: 380, Failed: 5`, avec les deux messages distincts ci-dessus.

- [ ] **Step 2: Cause A — aligner le filtre sur la projection**

Dans le `where` de `BuildTimePlayersQuery`, remplacer la condition équipe pour qu'elle porte sur `resolvedTeamId` au lieu de `team.Id` :

```csharp
&& (!options.TeamId.HasValue || resolvedTeamId == options.TeamId.Value)
```

- [ ] **Step 3: Vérifier que les 3 tests de la cause A passent**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo --filter "FullyQualifiedName~PlayingTime_TeamFilter_Works|FullyQualifiedName~TeamStatsEndpoint_ReturnsPlayingTimeSummary|FullyQualifiedName~AnalyticsService_UsesPlayingTimeForTeamStats"`
Expected: `Passed: 3, Failed: 0`

- [ ] **Step 4: Commit de la cause A, isolément**

```bash
git add HandballManagerAPI/Analytics/AnalyticsInfrastructure.cs
git commit -m "fix(analytics): team filter on playing time must use resolvedTeamId

The filter tested team.Id while the projection fell back to player.TeamId.
Any TimePlayers row whose TeamLabel did not exactly match a Team.Name was
counted without a team filter and invisible with one."
```

- [ ] **Step 5: Cause B — doter le client de test du convertisseur d'énum**

Enregistrer `JsonStringEnumConverter` dans les options de désérialisation utilisées par les helpers du client de test, de sorte que les énums traversent les tests comme elles traversent un vrai client. Ne pas changer la sérialisation de l'API, qui est correcte.

- [ ] **Step 6: Vérifier la suite entière**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo`
Expected: `Passed: 385, Failed: 0`

- [ ] **Step 7: Commit de la cause B**

```bash
git add HandballManagerAPI.Tests/TestInfrastructure.cs
git commit -m "test(api): deserialize string enums in the test HTTP client

The API serializes enums as strings; the test client used default options
and failed on ZoneMetricMode. A test-harness defect, not a production one."
```

---

# Phase A — API multi-valeurs

### Task 3: Champs pluriels et fusion dans le normalizer

**Files:**
- Modify: `HandballManagerCore/HandballManagerCore/HandballManagerCore/DTO/AnalyticsDtos.cs` (`StatsQueryOptionsDto:3`, `ComparePlayersRequestDto:369`, `PositionProfileCompareRequestDto:569`)
- Modify: `HandballManagerAPI/Analytics/StatsScopeNormalizer.cs`
- Test: `HandballManagerAPI.Tests/AnalyticsRulesTests.cs`

**Interfaces:**
- Produces:
  - Sur les 3 types de requête : `List<int> CompetitionIds`, `List<int> TeamIds`, `List<int> PositionIds`, `List<string> Seasons`, `List<string> Days`, `List<string> Months`, tous `= []`.
  - `NormalizedStatsScope` : les mêmes en `IReadOnlyList<…>`, les scalaires supprimés **sauf** `PlayerId`, `MatchId`, `From`, `To`, `Year`, `AttackId`, `DefenseId`, `Trigger`, `ShootShade` qui restent scalaires.
  - `StatsScopeNormalizer.Resolve(StatsQueryOptionsDto) -> NormalizedStatsScope` inchangée de signature.
  - `ToLegacyOptions()` renseigne **les deux** formes : les listes, et le scalaire quand la liste compte exactement un élément.

- [ ] **Step 1: Écrire les tests qui échouent**

Dans `AnalyticsRulesTests.cs` :

```csharp
[Fact]
public void Normalizer_MergesScalarIntoPluralWithoutLosingEither()
{
    var scope = StatsScopeNormalizer.Resolve(new StatsQueryOptionsDto
    {
        TeamId = 1,
        TeamIds = [2, 3],
    });

    Assert.Equal([1, 2, 3], scope.TeamIds);
}

[Fact]
public void Normalizer_DeduplicatesAndOrdersIds()
{
    var scope = StatsScopeNormalizer.Resolve(new StatsQueryOptionsDto
    {
        CompetitionId = 2,
        CompetitionIds = [3, 2, 2, 0, -1],
    });

    Assert.Equal([2, 3], scope.CompetitionIds);
}

[Fact]
public void Normalizer_UppercasesAndTrimsSeasonsAndDays()
{
    var scope = StatsScopeNormalizer.Resolve(new StatsQueryOptionsDto
    {
        Season = " 2024-2025 ",
        Seasons = ["2025-2026", "2024-2025"],
        Days = [" samedi ", "", "   "],
    });

    Assert.Equal(["2024-2025", "2025-2026"], scope.Seasons);
    Assert.Equal(["SAMEDI"], scope.Days);
}

[Fact]
public void Normalizer_ScalarOnlyBehavesExactlyAsBefore()
{
    var scope = StatsScopeNormalizer.Resolve(new StatsQueryOptionsDto { TeamId = 7, Season = "2025-2026" });

    Assert.Equal([7], scope.TeamIds);
    Assert.Equal(["2025-2026"], scope.Seasons);
}

[Fact]
public void Normalizer_RoundTripKeepsScalarWhenSingleValue()
{
    var legacy = StatsScopeNormalizer.Normalize(new StatsQueryOptionsDto { TeamIds = [9] });

    Assert.Equal(9, legacy.TeamId);
    Assert.Equal([9], legacy.TeamIds);
}
```

- [ ] **Step 2: Lancer les tests pour vérifier qu'ils échouent**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo --filter "FullyQualifiedName~AnalyticsRulesTests"`
Expected: FAIL à la compilation — `TeamIds` n'existe pas sur `StatsQueryOptionsDto`.

- [ ] **Step 3: Ajouter les champs aux 3 types de requête de Core**

Mêmes noms et mêmes types sur les trois. `Months` porte des clés `"YYYY-MM"`, non normalisées en majuscules (ce sont des chiffres).

- [ ] **Step 4: Implémenter la fusion dans `StatsScopeNormalizer`**

`Resolve` fusionne scalaire + liste par dimension : filtrer (`> 0` pour les ids, non-blanc pour les textes), `Distinct`, `Order`. Les saisons et journées passent par `NormalizeText` existant. Les mois ne sont pas uppercasés et sont validés en Task 4.

- [ ] **Step 5: Vérifier que les tests passent et que rien ne régresse**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo`
Expected: `Failed: 0`, total ≥ 390.

- [ ] **Step 6: Commit**

```bash
git add HandballManagerAPI/Analytics/StatsScopeNormalizer.cs HandballManagerAPI.Tests/AnalyticsRulesTests.cs
git commit -m "feat(scope): plural scope fields merged into lists by the normalizer"
```
(et un commit séparé dans le dépôt Core pour `AnalyticsDtos.cs`)

---

### Task 4: `MonthRangeResolver`

**Files:**
- Create: `HandballManagerAPI/Analytics/MonthRangeResolver.cs`
- Test: `HandballManagerAPI.Tests/MonthRangeResolverTests.cs`

**Interfaces:**
- Produces:
  - `public readonly record struct MonthRange(DateTime FromInclusive, DateTime ToExclusive)` — `ToExclusive` est le **premier jour du mois suivant à 00:00**, jamais le dernier jour du mois. `matchs.Date` est un `datetime(6)` : un match du 31 janvier à 20h30 serait exclu par une borne haute au 31 janvier 00:00. La comparaison est donc toujours `Date >= FromInclusive && Date < ToExclusive`, ce qui est à la fois correct et sargable.
  - `public static IReadOnlyList<MonthRange> MonthRangeResolver.Resolve(IEnumerable<string>? monthKeys)` — plages contiguës fusionnées, triées croissant, liste vide si aucune clé valide.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void Resolve_SingleMonth_ReturnsOneRange()
// ["2026-01"] -> [(2026-01-01, 2026-02-01)]

[Fact] public void Resolve_ConsecutiveMonths_MergesIntoOneRange()
// ["2026-01","2026-02"] -> [(2026-01-01, 2026-03-01)]

[Fact] public void Resolve_DisjointMonths_ReturnsTwoRanges()
// ["2026-01","2026-03"] -> [(2026-01-01,2026-02-01),(2026-03-01,2026-04-01)]

[Fact] public void Resolve_AcrossYearBoundary_MergesIntoOneRange()
// ["2025-12","2026-01"] -> [(2025-12-01, 2026-02-01)]

[Fact] public void Resolve_EndOfMonthWithTimeComponentIsIncluded()
// ["2026-01"] : la borne haute exclusive au 2026-02-01 00:00 inclut
// un match du 2026-01-31 à 20:30. Une borne au 2026-01-31 l'exclurait.

[Fact] public void Resolve_UnsortedAndDuplicated_IsOrderedAndDeduplicated()
// ["2026-03","2026-01","2026-01"] -> deux plages, janvier d'abord

[Fact] public void Resolve_InvalidKeysAreIgnored()
// ["2026-13","xxx","","2026-00","2026-1","2026-01"] -> une seule plage, janvier 2026

[Fact] public void Resolve_NullOrAllInvalid_ReturnsEmpty()
// null -> [] ; ["zzz"] -> []
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo --filter "FullyQualifiedName~MonthRangeResolverTests"`
Expected: FAIL — type introuvable.

- [ ] **Step 3: Implémenter `MonthRangeResolver.Resolve`**

Parser strict `^\d{4}-\d{2}$` avec mois dans `1..12` ; convertir en index absolu `year * 12 + (month - 1)` pour détecter la contiguïté ; fusionner les index consécutifs ; convertir chaque groupe en `MonthRange` via `DateTime.DaysInMonth`.

- [ ] **Step 4: Vérifier que les tests passent**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo --filter "FullyQualifiedName~MonthRangeResolverTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add HandballManagerAPI/Analytics/MonthRangeResolver.cs HandballManagerAPI.Tests/MonthRangeResolverTests.cs
git commit -m "feat(analytics): MonthRangeResolver — month keys to contiguous sargable date ranges"
```

---

### Task 5: Filtrage multi-valeurs dans les trois constructeurs de requête

**Files:**
- Modify: `HandballManagerAPI/Analytics/AnalyticsInfrastructure.cs` (`BuildEventsQuery:1058`, `BuildTimePlayersQuery:1201`, `BuildMatchesQuery:1267`)
- Test: `HandballManagerAPI.Tests/MultiScopeFilterTests.cs`

**Interfaces:**
- Consumes: les champs pluriels de Task 3, `MonthRangeResolver.Resolve` de Task 4.
- Produces: un périmètre multi-valeurs appliqué identiquement dans les trois constructeurs. `AnalyticsEventRow` et `TimePlayerAnalyticsRow` restent inchangés.
- L'API n'expose **aucun** compteur de matchs sans date : les pages disposent déjà de `ScopedMatches` en mémoire et le calculent localement via `ApplyScope` (Task 11). Ajouter un endpoint ou une méthode côté API serait un second chemin à maintenir pour la même information.

- [ ] **Step 1: Écrire les tests qui échouent**

Dans `MultiScopeFilterTests.cs`, sur `TestDbContextFactory.CreateContext()` :

```csharp
[Fact] public async Task TeamIds_UnionsBothTeams()
// TeamIds = [1,2] renvoie les lignes des deux équipes ; TeamId = 1 seul renvoie strictement moins

[Fact] public async Task Seasons_UnionsBothSeasons()
// Seasons = ["2024-2025","2025-2026"] = somme des deux périmètres pris séparément

[Fact] public async Task PositionIds_UnionsPositions()

[Fact] public async Task CompetitionIds_UnionsCompetitions()

[Fact] public async Task ScalarOnly_ProducesIdenticalResultToBefore()
// TeamId = 1 et TeamIds = [1] renvoient exactement le même ensemble

[Fact] public async Task Months_SingleRange_FiltersByDateRange()

[Fact] public async Task Months_DisjointRanges_IncludesBothAndExcludesTheGap()
// janvier + mars : un match de février est exclu

[Fact] public async Task Months_ExcludeMatchesWithoutDate()
// un match à Date = null est présent sans filtre mois, absent avec

[Fact] public async Task Months_IncludeMatchOnLastDayOfMonthWithTimeComponent()
// un match du 2026-01-31 à 20:30 est inclus par Months = ["2026-01"]
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo --filter "FullyQualifiedName~MultiScopeFilterTests"`
Expected: FAIL

- [ ] **Step 3: Porter les clauses en listes dans les trois constructeurs**

Motif, identique aux trois, calqué sur le `PlayerIds` existant (`:1076`) :

```csharp
if (options.TeamIds.Count > 0)
    query = query.Where(e => options.TeamIds.Contains(e.TeamId ?? 0));
```

`BuildTimePlayersQuery` est en syntaxe requête : utiliser la forme
`&& (options.TeamIds.Count == 0 || options.TeamIds.Contains(resolvedTeamId ?? 0))`, en conservant le `resolvedTeamId` corrigé en Task 2.

Pour les mois : obtenir les plages via `MonthRangeResolver.Resolve(options.Months)`, puis — une plage : `Date >= FromInclusive && Date < ToExclusive` ; plusieurs : composition d'un `OR` de ces encadrements par `Expression.OrElse` sur le paramètre de la requête. Dans les deux cas la condition implique `Date.HasValue`, ce qui exclut les matchs sans date.

**Ne pas** appliquer `MatchFilterNormalizer` aux valeurs dans la clause SQL : elles arrivent déjà normalisées du normalizer (Task 3).

- [ ] **Step 4: Vérifier que tout passe**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo`
Expected: `Failed: 0`

- [ ] **Step 5: Commit**

```bash
git add HandballManagerAPI/Analytics/AnalyticsInfrastructure.cs HandballManagerAPI.Tests/MultiScopeFilterTests.cs
git commit -m "feat(analytics): multi-value scope filtering in the three query builders"
```

---

### Task 6: Le périmètre traverse intact le chemin d'export

Deux défauts du même chemin : les cinq clones tronquent le périmètre, et les libellés et noms de fichiers supposent une saison unique.

**Files:**
- Modify: `HandballManagerAPI/Analytics/AnalyticsService.cs:637`, `PlayerStatsService.cs:830`, `SpatialStatsService.cs:351`, `LeagueAnalyticsService.cs:186`, `AnalyticsExportService.cs:1219`
- Modify: `HandballManagerAPI/Analytics/AnalyticsExportService.cs:466` (feuille de métadonnées), `:1199`, `:1202-1203` (`BuildFileName`)
- Modify: `HandballManagerAPI/Analytics/SeasonPlayerExportWriter.cs:189`, `:259`
- Test: `HandballManagerAPI.Tests/AnalyticsExportServiceTests.cs`

**Interfaces:**
- Consumes: les champs pluriels de Task 3.
- Produces:
  - Les cinq clones recopient l'intégralité du périmètre. Celui de l'export cesse de perdre `PlayerIds`, `MatchId`, `AttackId`, `DefenseId`, `Trigger`, `ShootShade`.
  - `AnalyticsExportService.FormatScopeLabel(IReadOnlyList<string> values, string emptyLabel) -> string` — joint par `+` jusqu'à trois valeurs, renvoie `"{n}-valeurs"` au-delà, `emptyLabel` si vide. Utilisée par la feuille de métadonnées et par `BuildFileName`.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact]
public void AllCloneOptions_PreserveEveryScopeField()
// Pour chacun des cinq clones : partir d'un DTO dont TOUS les champs sont
// renseignés (y compris les 6 que l'export perd aujourd'hui et les 6 pluriels),
// cloner, et comparer champ par champ. Le clone de l'export doit échouer avant le fix.

[Fact] public void FormatScopeLabel_JoinsUpToThreeValues()
// ["2024-2025","2025-2026"] -> "2024-2025+2025-2026"

[Fact] public void FormatScopeLabel_AbbreviatesBeyondThree()
// 4 saisons -> "4-saisons" (nom de fichier exploitable)

[Fact] public void FormatScopeLabel_EmptyUsesFallback()
// [] -> "All"

[Fact] public void BuildFileName_WithTwoSeasons_ContainsBothAndStaysValid()
// pas de caractère interdit, longueur raisonnable
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo --filter "FullyQualifiedName~AnalyticsExportServiceTests"`
Expected: FAIL sur le clone de l'export et sur `FormatScopeLabel` introuvable.

- [ ] **Step 3: Compléter les cinq clones**

- [ ] **Step 4: Implémenter `FormatScopeLabel` et l'utiliser aux quatre sites de libellé**

Remplacer `opts.Season ?? opts.Year?.ToString() ?? "All"` par `FormatScopeLabel(opts.Seasons, opts.Year?.ToString() ?? "All")`, aux deux sites de `AnalyticsExportService` et aux deux de `SeasonPlayerExportWriter`.

- [ ] **Step 5: Vérifier**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo`
Expected: `Failed: 0`

- [ ] **Step 6: Commit**

```bash
git commit -m "fix(export): carry the whole scope through clones, labels and file names

The export CloneOptions silently dropped PlayerIds, MatchId, AttackId,
DefenseId, Trigger and ShootShade. Labels and file names assumed one season."
```

---

### Task 7: `BuildOptions` et les 31 signatures d'endpoints

**Files:**
- Modify: `HandballManagerAPI/Controllers/StatsController.cs` (`BuildOptions:936`, `ParseIds:973`, les 31 endpoints)
- Test: `HandballManagerAPI.Tests/MultiScopeEndpointTests.cs`

**Interfaces:**
- Consumes: champs pluriels (Task 3), filtrage (Task 5).
- Produces:
  - `ParseTexts(string? value) -> List<string>` — pendant textuel de `ParseIds`, découpe sur `,` `;` `|`, conserve les espaces internes (un nom de journée peut en contenir), supprime les entrées vides, `Distinct`.
  - `BuildOptions` gagne six paramètres optionnels : `string? competitionIds = null, string? teamIds = null, string? positionIds = null, string? seasons = null, string? days = null, string? months = null`, placés **après** les existants pour ne casser aucun appel positionnel.
  - Chaque endpoint gagne les `[FromQuery]` correspondants, en `string?`.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public async Task PlayersEndpoint_TeamIdsCsv_FiltersUnion()
// GET /api/stats/players?teamIds=1,2

[Fact] public async Task PlayersEndpoint_ScalarTeamId_StillBehavesIdentically()
// GET ?teamId=1 et ?teamIds=1 renvoient le même corps

[Fact] public async Task PlayersEndpoint_ScalarAndPluralTogether_Unions()
// GET ?teamId=1&teamIds=2 -> périmètre {1,2}   (Review Focus 1)

[Fact] public async Task PlayersEndpoint_DegenerateCsvIsIgnored()
// GET ?teamIds=abc,-1,0 et ?seasons=,,%20, se comportent comme sans le paramètre,
// pas comme un périmètre vide                   (Review Focus 2)

[Fact] public async Task PlayersEndpoint_AllTeamsSelected_UrlStaysUsable()
// 14 ids en CSV : réponse 200, et l'URL construite reste sous 2000 caractères
//                                                  (Review Focus 4)

[Fact] public async Task OverviewEndpoint_SeasonsCsv_FiltersUnion()
[Fact] public async Task RankingsEndpoint_MonthsCsv_FiltersByDateRanges()
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo --filter "FullyQualifiedName~MultiScopeEndpointTests"`
Expected: FAIL — paramètres inconnus, périmètre non filtré.

- [ ] **Step 3: Implémenter `ParseTexts` et étendre `BuildOptions`**

- [ ] **Step 4: Étendre les 31 signatures**

Les 25 endpoints qui appellent `BuildOptions` reçoivent les six paramètres et les transmettent. Les 6 qui ne construisent pas de périmètre (`legends:108`, `matches/{id}/players:718`, `matches/{id}/spatial:729`, `matches/{id}/summary:744`, `compare/players:751`, `matches/{id}/runs:924`) sont laissés tels quels — leur périmètre est l'identifiant du match.

- [ ] **Step 5: Vérifier**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo`
Expected: `Failed: 0`

- [ ] **Step 6: Commit**

```bash
git commit -m "feat(api): plural CSV scope parameters on the stats endpoints"
```

---

### Task 8: Aligner la cohorte de percentiles sur le périmètre

Si la joueuse est calculée sur deux saisons et la cohorte sur une, le percentile paraît normal et ne veut rien dire.

**Files:**
- Modify: `HandballManagerAPI/Analytics/CohortAnalyticsService.cs` (`CohortQuery:13`, `BuildScopeOptions:198`, `GetPlayerBenchmarkAsync`), `PositionProfileService.cs:78-107`
- Modify: `HandballManagerAPI/Controllers/AnalyticsController.cs` (passage des pluriels)
- Test: `HandballManagerAPI.Tests/MultiScopeFilterTests.cs`

**Interfaces:**
- Consumes: champs pluriels (Task 3), filtrage (Task 5).
- Produces:
  - `CohortQuery` porte `IReadOnlyList<int> CompetitionIds`, `TeamIds`, `IReadOnlyList<string> Seasons`, `Days`, `Months` à la place des scalaires.
  - `ICohortAnalyticsService.GetPlayerBenchmarkAsync(int playerId, StatsQueryOptionsDto scope, CancellationToken)` remplace la surcharge `(int, int?, string?, …)` : le périmètre voyage entier au lieu d'être recomposé.
  - Le poste de cohorte reste dérivé de `playerAcc.PositionCode` (`:109-110`) — **inchangé**, le filtre de poste ne le redéfinit pas.

- [ ] **Step 1: Écrire le test d'invariant qui échoue**

```csharp
[Fact]
public async Task Benchmark_CohortAndPlayerShareTheSameMatchSet()
// Avec Seasons = ["2024-2025","2025-2026"], la cohorte contient les accumulateurs
// des deux saisons : CohortSize est strictement supérieur à celui obtenu avec
// Seasons = ["2024-2025"] seul, sur un jeu seedé où la 2e saison ajoute des joueuses.

[Fact]
public async Task Benchmark_CohortPositionStillComesFromThePlayerNotTheFilter()
// PositionIds = [autre poste] ne change pas la position de cohorte renvoyée.
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo --filter "FullyQualifiedName~Benchmark_Cohort"`
Expected: FAIL

- [ ] **Step 3: Faire voyager le périmètre entier jusqu'à la cohorte**

Remplacer `BuildScopeOptions(competitionId, season)` par une projection du `StatsQueryOptionsDto` reçu. Dans `PositionProfileService`, cesser de forcer `TeamId = null` : le périmètre de cohorte est celui de la requête.

- [ ] **Step 4: Vérifier**

Run: `dotnet test HandballManagerAPI.Tests/HandballManagerAPI.Tests.csproj --nologo`
Expected: `Failed: 0`

- [ ] **Step 5: Commit**

```bash
git commit -m "fix(analytics): percentile cohort must share the player's scope"
```

---

# Phase B — Client

### Task 9: DTO client et sérialisation CSV

**Files:**
- Modify: `handwstzat/Models/Contracts/ApiContracts.cs` (`StatsQueryOptionsDto:7`, `ComparePlayersRequestDto:389`, `PositionProfileCompareRequestDto:581`)
- Modify: `handwstzat/Services/Api/ApiQueryBuilder.cs` (`AddCsv:41`, `FromStatsOptions:88`)
- Test: `handwstzat/HandWStat.Tests/Unit/MultiSelectFilterTests.cs`
- Modify: `handwstzat/HandWStat.Tests/HandWStat.Tests.csproj` (lien du nouveau fichier de test — déjà couvert par le glob `Unit/`, à vérifier)

**Interfaces:**
- Produces:
  - Les mêmes six champs pluriels que Task 3, à l'identique, sur les trois DTO de la copie client.
  - `ApiQueryBuilder.AddCsv(string name, IEnumerable<string>? values)` — nouvelle surcharge : ignore les valeurs blanches, `Trim`, `Distinct` ordinal-insensible, omet le paramètre si rien ne reste.
  - `FromStatsOptions` émet `competitionIds`, `teamIds`, `positionIds`, `seasons`, `days`, `months` en plus des scalaires.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void FromStatsOptions_EmitsPluralCsvParameters()
// TeamIds = [5,7], Seasons = ["2024-2025","2025-2026"]
// -> contient "teamIds=5%2C7" et "seasons=2024-2025%2C2025-2026"

[Fact] public void FromStatsOptions_OmitsEmptyPluralParameters()
// listes vides -> aucun des six noms n'apparaît dans l'URL

[Fact] public void FromStatsOptions_StillEmitsScalarsForBackwardCompatibility()
// TeamId = 5 -> contient "teamId=5"

[Fact] public void AddCsv_String_IgnoresBlankAndDeduplicates()
// [" A ", "", "a", null] -> "A"
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `cd handwstzat && dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo --filter "FullyQualifiedName~MultiSelectFilterTests"`
Expected: FAIL

- [ ] **Step 3: Ajouter les champs et la surcharge, étendre `FromStatsOptions`**

- [ ] **Step 4: Vérifier**

Run: `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo`
Expected: `Failed: 0`, total ≥ 1483

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(api-client): plural scope fields serialized as CSV query parameters"
```

---

### Task 10: Périmètre partagé en listes

**Files:**
- Modify: `handwstzat/Services/AnalysisScopeService.cs:3`
- Modify: `handwstzat/Models/Analytics/FilterModels.cs` (`DashboardFilterState`, `ToStatsQueryOptions:39`)
- Modify: `handwstzat/Models/Analytics/ExportModels.cs:164` (`ExportScopeState.FromSnapshot`, `ToDisplayLine`)
- Test: `handwstzat/HandWStat.Tests/Unit/MultiSelectFilterTests.cs`

**Interfaces:**
- Produces:
  - `AnalysisScopeSnapshot(IReadOnlyList<int> CompetitionIds, IReadOnlyList<string> CompetitionNames, IReadOnlyList<int> TeamIds, IReadOnlyList<string> TeamNames, IReadOnlyList<int> PositionIds, IReadOnlyList<string> Seasons, IReadOnlyList<string> Days, IReadOnlyList<string> Months)`, avec `Empty` et `HasValue` conservés.
  - `DashboardFilterState` : `CompetitionIds`, `TeamIds`, `PositionIds`, `Seasons`, `Days`, `Months` en `List<…>` à la place des scalaires correspondants. `MatchId`, `Year`, `From`, `To`, `AttackId`, `DefenseId`, `Trigger`, `ShootShade`, `RankingMetric`, `Top`, `SpotlightPlayerId` restent inchangés.
  - `ToStatsQueryOptions()` recopie les listes.
  - `ExportScopeState` : listes + `ToDisplayLine()` qui joint par `, ` et abrège au-delà de trois valeurs (`« 4 équipes »`).

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void Snapshot_HasValue_TrueWhenAnyDimensionHasOneValue()
[Fact] public void Snapshot_Empty_HasNoValue()
[Fact] public void FilterState_ToStatsQueryOptions_CarriesEveryPluralDimension()
[Fact] public void ExportScope_ToDisplayLine_JoinsUpToThreeThenAbbreviates()
// ["ALBI","METZ"] -> "ALBI, METZ" ; 4 équipes -> "4 équipes"
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo --filter "FullyQualifiedName~MultiSelectFilterTests"`
Expected: FAIL à la compilation

- [ ] **Step 3: Migrer les trois types**

Le changement de type du record casse la compilation des sept consommateurs — c'est attendu, ils sont migrés en Task 13. Pour garder cette tâche compilable, corriger au plus court les sites d'appel (prendre la première valeur) et laisser la bascule UI à Task 13.

- [ ] **Step 4: Vérifier**

Run: `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo`
Expected: `Failed: 0`

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(scope): AnalysisScopeSnapshot and DashboardFilterState carry lists"
```

---

### Task 11: `MatchFilterCatalog` — périmètre, cascades, matchs sans date

**Files:**
- Modify: `handwstzat/Models/Analytics/MatchFilterCatalog.cs`
- Test: `handwstzat/HandWStat.Tests/Unit/MultiSelectFilterTests.cs`

**Interfaces:**
- Consumes: rien des tâches précédentes.
- Produces:
  - `GetDays(IEnumerable<MatchListItemDto> matches, IReadOnlyList<string> seasons)`
  - `GetMonths(IEnumerable<MatchListItemDto> matches, IReadOnlyList<string> seasons)` — renvoie `IReadOnlyList<(string Key, string Label)>` comme aujourd'hui.
  - `ApplyScope(IEnumerable<MatchListItemDto> matches, IReadOnlyList<string> seasons, IReadOnlyList<string> days, IReadOnlyList<string> months) -> ScopeResult`
  - `public readonly record struct ScopeResult(IReadOnlyList<MatchListItemDto> Matches, int ExcludedUndatedCount)`
  - `PruneToAvailable(IReadOnlyList<string> selected, IEnumerable<string> available) -> IReadOnlyList<string>` — élague une sélection devenue hors périmètre.
  - Les surcharges mono-valeur existantes (`GetDays(matches, string?)`, `GetMonths(matches, string?)`, `ApplySeasonAndDay`) sont **conservées** et délèguent, pour ne pas casser les appelants existants.

- [ ] **Step 1: Écrire les tests qui échouent**

```csharp
[Fact] public void ApplyScope_TwoSeasons_ReturnsUnion()
[Fact] public void ApplyScope_Months_FiltersAndCountsUndated()
// un match à Date = null : présent sans mois, absent avec, et ExcludedUndatedCount == 1
//                                                     (Review Focus 5)
[Fact] public void ApplyScope_NoSelection_ReturnsEverythingAndCountsNothing()
[Fact] public void GetMonths_ConstrainedByMultipleSeasons()
[Fact] public void PruneToAvailable_DropsSelectionsOutsideScope()
// sélection ["2026-01","2026-05"], disponible ["2026-01"] -> ["2026-01"]
//                                                     (Review Focus 3)
[Fact] public void PruneToAvailable_EmptyResultMeansNoConstraint()
// aucune valeur commune -> [] (donc dimension non contraignante, pas écran vide)
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo --filter "FullyQualifiedName~MultiSelectFilterTests"`
Expected: FAIL

- [ ] **Step 3: Implémenter**

Comparaisons de saison et journée en `OrdinalIgnoreCase` via le `Clean` existant. Les mois sont comparés sur la clé `yyyy-MM` dérivée de `MatchListItemDto.Date`.

- [ ] **Step 4: Vérifier**

Run: `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo`
Expected: `Failed: 0`

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(filters): ApplyScope over season/day/month lists, with undated match accounting"
```

---

### Task 12: Composant `MultiChipFilter`

**Files:**
- Create: `handwstzat/Models/Analytics/ChipFilterModel.cs`
- Create: `handwstzat/Components/Shared/MultiChipFilter.razor`
- Modify: `handwstzat/HandWStat.Tests/HandWStat.Tests.csproj` (ajouter `<Compile Include="..\Models\Analytics\ChipFilterModel.cs" …/>` et `<RazorComponent Include="..\Components\Shared\MultiChipFilter.razor" …/>`)
- Test: `handwstzat/HandWStat.Tests/Unit/MultiSelectFilterTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record ChipOption<TValue>(TValue Value, string Label)`
  - `public static class ChipFilterModel` avec
    `Toggle<TValue>(IReadOnlyList<TValue> selected, TValue value) -> IReadOnlyList<TValue>`,
    `Order<TValue>(IReadOnlyList<ChipOption<TValue>> options, IReadOnlyList<TValue> selected) -> IReadOnlyList<ChipOption<TValue>>` (sélectionnées en tête, ordre d'origine préservé à l'intérieur de chaque groupe),
    `VisibleCount(int total, int collapsedRows, int perRow, bool expanded) -> int`.
  - `MultiChipFilter<TValue>` paramètres : `Label` (`string`), `Options` (`IReadOnlyList<ChipOption<TValue>>`), `Selected` (`IReadOnlyList<TValue>`), `SelectedChanged` (`EventCallback<IReadOnlyList<TValue>>`), `AllLabel` (`string`, défaut `"Tous"`), `Collapsible` (`bool`, défaut `true`).
  - Rendu : un `role="group"` étiqueté par `Label`, une puce « tous » active quand `Selected` est vide, une puce `role="checkbox" aria-checked` par option, un bouton de dépliage quand `Collapsible` et que des options sont masquées.

- [ ] **Step 1: Écrire les tests qui échouent**

Logique pure :

```csharp
[Fact] public void Toggle_AddsThenRemoves()
[Fact] public void Order_PutsSelectedFirstPreservingOriginalOrder()
[Fact] public void VisibleCount_CollapsedShowsTwoRows_ExpandedShowsAll()
```

Rendu **et interaction**, via **bUnit 2.15.2** — devenu disponible dans
`HandWStat.Tests.csproj` le 2026-12-05 (ajouté par le chantier recrutement). C'est
mieux que le `HtmlRenderer` de `MetricComponentTests` : bUnit permet de cliquer une
puce et d'asserter que `SelectedChanged` a tiré avec la bonne liste, ce que le
rendu statique ne peut pas faire.

```csharp
[Fact] public void MultiChipFilter_NoSelection_MarksAllChipActive()
[Fact] public void MultiChipFilter_EachChipIsAnAriaCheckbox()
// autant de role="checkbox" que d'options visibles, aria-checked="true" sur les sélectionnées
[Fact] public void MultiChipFilter_GroupIsLabelledByDimensionName()
[Fact] public void MultiChipFilter_ClickingAnUnselectedChip_RaisesSelectedChangedWithItAdded()
[Fact] public void MultiChipFilter_ClickingASelectedChip_RaisesSelectedChangedWithItRemoved()
[Fact] public void MultiChipFilter_ClickingAll_RaisesSelectedChangedWithEmptyList()
[Fact] public void MultiChipFilter_CollapsedLongDimension_HidesOverflowAndShowsExpandButton()
```

- [ ] **Step 2: Lancer pour vérifier l'échec**

Run: `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo --filter "FullyQualifiedName~MultiChipFilter"`
Expected: FAIL

- [ ] **Step 3: Implémenter `ChipFilterModel` puis `MultiChipFilter.razor`**

Réutiliser les classes CSS des chips de poste existantes de `Players.razor` plutôt que d'en créer.

- [ ] **Step 4: Vérifier**

Run: `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo`
Expected: `Failed: 0`

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(ui): MultiChipFilter — accessible multi-select chip group"
```

---

### Task 13: Bascule des sept composants

**Files:**
- Modify: `handwstzat/Components/Pages/Players.razor`, `Teams.razor`, `Matches.razor`, `Compare.razor`, `Dashboard.razor`, `PositionProfiles.razor(.cs)`, `Export.razor`, `Home.razor.cs`

**Interfaces:**
- Consumes: `MultiChipFilter` (Task 12), `ApplyScope`/`PruneToAvailable` (Task 11), `AnalysisScopeSnapshot` et `DashboardFilterState` en listes (Task 10), `FromStatsOptions` (Task 9).

- [ ] **Step 1: Remplacer les `<select>` de périmètre par `MultiChipFilter`**

Six dimensions par page, selon ce que la page expose aujourd'hui. `Collapsible="false"` pour saison et poste, `true` pour équipe, compétition, journée, mois.

- [ ] **Step 2: Brancher l'anti-rebond**

350 ms sur la publication du périmètre, avec annulation de la vague précédente par `CancellationToken`, dans le gestionnaire commun de chaque page (`OnScopeSelectionChangedAsync` et équivalents).

- [ ] **Step 3: Brancher la cascade et l'indicateur de matchs sans date**

Après chaque changement, élaguer mois et journées avec `PruneToAvailable`, et afficher `ExcludedUndatedCount` dans la barre quand il est non nul et qu'un mois est coché.

- [ ] **Step 4: Rendre les liens profonds multi-valeurs**

Les pages qui exposent déjà des paramètres de requête (`Compare` avec `[SupplyParameterFromQuery(Name = "playerIds")]`, `Matches` avec `matchId`) reçoivent les six dimensions en CSV, lues au même endroit que les paramètres existants et appliquées au périmètre initial. Un lien partagé doit restituer la sélection complète.

Test à ajouter dans `MultiSelectFilterTests.cs` (logique de parsing seule, hors composant) :

```csharp
[Fact] public void ParseScopeFromQuery_RoundTripsEveryDimension()
// "teamIds=1,2&seasons=A,B&months=2026-01" -> périmètre équivalent, et
// la réémission produit la même chaîne (ordre stable).
[Fact] public void ParseScopeFromQuery_IgnoresUnknownAndMalformedValues()
```

- [ ] **Step 5: Compiler et lancer la suite**

Run: `dotnet build HandWStat.csproj -f net10.0-windows10.0.19041.0 --nologo` puis `dotnet test HandWStat.Tests/HandWStat.Tests.csproj --nologo`
Expected: build sans nouvel avertissement, `Failed: 0`

- [ ] **Step 6: Commit**

```bash
git commit -m "feat(ui): multi-select chip filters on all six pages and export"
```

---

# Phase C — Validation réelle et mise en service

### Task 14: Valider contre la base réelle, en lecture seule

Les tests API tournent sur EF InMemory : ils ne prouvent rien sur la traduction SQL ni sur les plans. C'est ici que l'anti-objectif « régression de performance » est tenu.

**Files:** aucun (vérification)

- [ ] **Step 1: Compter les matchs sans date**

Requête de lecture seule `SELECT COUNT(*) FROM matchs WHERE Date IS NULL;` via SSH. Résultat à consigner dans le plan : il dit si l'indicateur de Task 11 est utile ou théorique.

- [ ] **Step 2: Vérifier l'égalité de cumulation**

Pour une joueuse ayant joué deux saisons : les numérateurs renvoyés par `?seasons=A,B` égalent la somme des numérateurs de `?season=A` et `?season=B`, et les taux sont recalculés depuis ces sommes et non moyennés.
Expected: égalité exacte sur les compteurs ; taux cohérent avec `numérateur_total / dénominateur_total`.

- [ ] **Step 3: Vérifier les plans d'exécution**

`EXPLAIN` sur la requête mois à une plage puis à deux plages disjointes.
Expected: utilisation d'un index sur `Date` (`IX_matchs_Date`, `IX_matchs_Season_Date` ou `IX_matchs_Season_Day_Date`) dans les deux cas, pas de `type: ALL` sur `matchs`.

- [ ] **Step 4: Consigner les résultats**

Ajouter une section « Validation réelle » au design doc avec les trois résultats. Si un plan dégénère, revenir à Task 5 avant d'aller plus loin.

- [ ] **Step 5: Commit**

```bash
git commit -m "docs(filters): record real-database validation results"
```

---

### Task 15: Déployer l'API puis vérifier visuellement

L'API doit partir avant le client : un client neuf envoyant `seasons=` à l'API actuelle recevrait des chiffres non filtrés **sans erreur**.

**Files:** aucun (déploiement et vérification)

- [ ] **Step 1: Déployer l'API via SSH**

Suivre `HandballManagerAPI/docs/foundation/API-DEPLOYMENT-RUNBOOK.md` (branche `feature/legends-stats-v1`, commit `ada04a2`) — procédure éprouvée sur un déploiement réel, pas théorique. Trois pièges qu'elle documente :

1. **L'unité systemd code en dur le chemin de release** (`WorkingDirectory` + `ExecStart`). Le symlink `current` dans `/home/opc/api/application/` est un vestige que l'unité ignore : s'y fier ne déploie rien. Déployer impose de réécrire l'unité, puis `daemon-reload`, puis `restart`.
2. **Ne pas publier `appsettings*.json`.** La configuration de production vit dans le répertoire de release et n'est pas dans le dépôt ; la copie suivie par git a `HandDbCon`, `JwtSettings.SecretKey`, `ClientId` et `ClientSecret` vides. Publier la sortie telle quelle écrase la config et coupe l'API. Retirer ces fichiers de la publication, puis reprendre ceux de la release active.
3. **Mettre à jour `APP_GIT_COMMIT_SHA` dans l'unité**, sinon `/api/system/version` renvoie `gitCommitSha: null` et le contrôle de santé ne prouve rien sur ce qui tourne réellement.

**Attention à la lignée :** la production tourne sur `57cca77`, issu de `feature/legends-stats-v1`, alors que ce chantier part de `285de1a` sur `feature/admin-product-completion-v1`. Vérifier ce que la prod contient réellement avant de déployer, et s'assurer que les 4 compteurs de `PlayerGlobalStatsDto` déjà en production ne sont pas perdus par le déploiement.

- [ ] **Step 2: Vérifier la compatibilité ascendante en production**

Un appel avec les paramètres scalaires actuels doit renvoyer exactement ce qu'il renvoyait avant le déploiement.

- [ ] **Step 3: Vérifier chaque page dans l'application**

Ouvrir les sept écrans. Pour chacun : relever les **erreurs console JavaScript** et les **échecs réseau 4xx/5xx**, cocher deux valeurs dans au moins trois dimensions, et vérifier que les chiffres changent.

- [ ] **Step 4: Vérifier le responsive et l'accessibilité**

Largeur ~375 px et largeur bureau. Navigation clavier des puces, `aria-checked` annoncé, ordre de tabulation, contraste des puces sélectionnées.

- [ ] **Step 5: Capture d'écran d'une barre en sélection multiple**

À joindre au rapport final.

---

## Notes de réalisation

- Les outils Playwright et Chrome DevTools MCP **ne se connectent pas** dans cette session. Si la vérification visuelle de Task 15 ne peut pas être faite par navigateur piloté, le dire explicitement dans le rapport final plutôt que de supposer le rendu correct.
- Les tâches 3 à 8 touchent deux dépôts (Core et API). Commiter séparément dans chacun.
- Après Task 10, le client ne compile pas tant que Task 13 n'est pas finie sur les sept composants : ces deux tâches ne doivent pas être interrompues par une livraison intermédiaire.
