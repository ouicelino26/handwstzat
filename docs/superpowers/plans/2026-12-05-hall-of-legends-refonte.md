# Hall of Legends — refonte UI/UX + stats manquantes — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Enrichir visuellement le Hall of Legends et y faire apparaître cinq statistiques de handball déjà calculées par l'API mais jamais exposées, en déployant la partie serveur en production.

**Architecture :** Quatre champs sont ajoutés au DTO partagé `PlayerGlobalStatsDto` (dépôt Core) et affectés depuis l'accumulateur existant dans `PlayerStatsService.ToGlobalDto` (dépôt API), puis l'API est republiée. Côté client MAUI Blazor Hybrid, toute la logique de la page (classements, jauges, dominance, records) est extraite de `LegendsBase` vers un `LegendsBoardBuilder` pur et testable — le projet de test n'a pas bUnit, donc seule la logique extraite est couverte automatiquement. Le template et le CSS sont ensuite retravaillés section par section.

**Tech Stack :** C# / .NET 10 (client MAUI Blazor Hybrid : android, ios, maccatalyst, windows), .NET 8 (Core + API), xUnit 2.9.3 sans bUnit, CSS scopé sur tokens de design maison.

**Spec :** [docs/superpowers/specs/2026-12-05-hall-of-legends-refonte-design.md](../specs/2026-12-05-hall-of-legends-refonte-design.md)

## Global Constraints

- Les tokens `--paper-*` (champagne) restent réservés exclusivement à la section The Legend.
- Toute métrique à zéro est masquée ; tout taux non retenu par `AnalyticsQualityPolicy` s'affiche `—`.
- Les métriques de **tri** des quatre onglets ne changent pas (seule la sélection de The Legend change, §7.3 de la spec).
- Les breakpoints existants sont conservés : 900 / 768 / 480 / 380 px.
- Tout mouvement ajouté est neutralisé sous `prefers-reduced-motion: reduce`.
- Sémantique ARIA des onglets complétée : `role="tablist"` / `role="tab"` / `aria-selected` / `aria-controls`, `role="tabpanel"` + `aria-labelledby` sur le Wall, `tabindex` glissant et navigation aux flèches.
- Les seuils d'échantillon sont des `public const` du builder, référencés par les tests — jamais de littéral dupliqué (convention maison : `SpatialAnalyticsBuilder.MinShotZoneSample`, `TeamAnalyticsBuilder.MinTeamShotSample`).
- Aucune migration de base de données : le changement serveur est purement additif et rétrocompatible.
- Le client ne référence pas Core (`HandWStat.csproj` n'a aucune `ProjectReference`) : les deux copies du DTO se modifient séparément.

## Préconditions

À faire **avant** la Tâche 1, et non négociable :

- **Créer une branche dédiée dans chacun des trois dépôts.** La branche courante de `handwstzat`
  est `fix/player-position-badges-v3`, sans rapport avec ce travail.
- **Le working tree de `handwstzat` contient environ 750 lignes non commitées sur 14 fichiers**
  (chantier filtre-mois sur `MatchFilterCatalog.cs` / `Players.razor` / `Teams.razor`, chantier
  `RecruitmentScoring`, plusieurs `.razor.css`, `wwwroot/app.css`, et un
  `Services/Recruitment/RecruitmentScoring.cs.bak`). Rien de tout cela ne m'appartient.
  Aucun fichier de ce plan ne recoupe cette liste, **sauf** `HandWStat.Tests/HandWStat.Tests.csproj`
  qui est déjà modifié — ne pas y toucher (le projet est SDK-style, un nouveau fichier de test est
  pris par glob sans édition du csproj).
  Conséquence : **chaque `git add` ne nomme que ses propres fichiers**, jamais `git add -A` ni
  `git add .`. Lancer `git status` avant chaque commit et vérifier ce qui est mis en index.
- **`HandballManagerAPI.sln` ne restaure pas** (MSB3202 : chemin cassé vers `HandballManagerCore`,
  également dans `HandballManagerWeb.csproj` et `HandballManagerAPI.Tests.csproj`). Seuls les
  builds et tests **par csproj** fonctionnent — c'est pourquoi toutes les commandes de ce plan
  ciblent un projet et jamais la solution. Ne pas partir en diagnostic sur cette erreur : elle
  préexiste à ce chantier.
- **La suite de tests de l'API tourne sur EF Core InMemory** (`HandballManagerAPI.Tests/TestInfrastructure.cs:25`).
  C'est suffisant ici — la Tâche 1 ne modifie aucune requête, seulement un mapping d'objet — mais
  des tests verts ne prouveraient rien sur une traduction SQL si le périmètre dérivait.

## Review Focus

Classes d'entrée que la spec implique mais qu'aucune tâche n'exercerait sans ces lignes. Chacune a son test rattaché à la tâche qui détient le code.

1. **Liste de joueuses vide** → `Build` doit renvoyer un board vide sans exception, pas un `null` déréférencé (Tâche 4).
2. **Valeur du leader à zéro** dans une catégorie → le ratio de jauge ne doit pas diviser par zéro (Tâche 4).
3. **Médiane nulle ou catégorie sous l'effectif minimum** → catégorie écartée du calcul de dominance, pas de ratio infini (Tâche 5).
4. **Payload d'API antérieure** (les 4 champs absents donc à 0) → toutes les nouvelles métriques et cartes de record disparaissent, la page retombe exactement sur son contenu actuel (Tâche 6).
5. **Égalité de valeurs** entre deux joueuses → l'ordre doit être déterministe, sinon le classement change d'un rendu à l'autre (Tâche 4).

---

## Phase 1 — Serveur (Core + API + déploiement)

### Task 1: Exposer les 4 statistiques dans le DTO global

**Files:**
- Modify: `C:\Users\donovan.bierque\source\repos\ouicelino26\HandballManagerCore\HandballManagerCore\HandballManagerCore\DTO\AnalyticsDtos.cs:74-112` (classe `PlayerGlobalStatsDto`)
- Modify: `C:\Users\donovan.bierque\source\repos\ouicelino26\HandballManagerAPI\HandballManagerAPI\Analytics\PlayerStatsService.cs:533-566` (`ToGlobalDto`)
- Test: `C:\Users\donovan.bierque\source\repos\ouicelino26\HandballManagerAPI\HandballManagerAPI.Tests\B2AnalyticsTests.cs`

**Interfaces:**
- Consumes : `PlayerStatsAccumulator.CounterSuccesses`, `.ForcedPassages`, `.PenaltiesWon`, `.GoalkeeperPenaltySaves` (déjà publics, `AnalyticsInfrastructure.cs:630/632/637/640`).
- Produces : 4 propriétés `int` sur `PlayerGlobalStatsDto` — `CounterCount`, `ForcedPassageCount`, `PenaltiesWonCount`, `PenaltySaveCount`. Le client les redéclare à l'identique en Tâche 3.

Rappel de mapping, vérifié par nom d'événement — ne pas confondre `ForcedPassages` (« Provoque Passage force », défensif) avec `PassageEnForce` (« Passage en force », perte de balle) :

| Propriété DTO | Accumulateur | Événement source |
|---|---|---|
| `CounterCount` | `CounterSuccesses` | `Contre Reussi` |
| `ForcedPassageCount` | `ForcedPassages` | `Provoque Passage force` |
| `PenaltiesWonCount` | `PenaltiesWon` | `Penalty obtenu` |
| `PenaltySaveCount` | `GoalkeeperPenaltySaves` | `Gardien arrete le penalty` |

- [ ] **Step 1: Write the failing test**

Ajouter à la fin de `B2AnalyticsTests.cs`. Le classifieur travaille sur `Event.Name` et ignore l'`Id`, donc les ids sont libres.

```csharp
[Fact]
public async Task GlobalStats_Exposes_Counter_ForcedPassage_PenaltiesWon_PenaltySaves()
{
    using var ctx = MakeCtx();
    SeedBase(ctx);
    ctx.Events.AddRange(
        new Event { Id = 20, Name = "Contre Reussi" },
        new Event { Id = 21, Name = "Provoque Passage force" },
        new Event { Id = 22, Name = "Penalty obtenu" },
        new Event { Id = 23, Name = "Gardien arrete le penalty" });
    ctx.MatchEvents.AddRange(
        Ev(1, 20, "MT1", TimeSpan.FromMinutes(1)),
        Ev(2, 20, "MT1", TimeSpan.FromMinutes(2)),
        Ev(3, 21, "MT1", TimeSpan.FromMinutes(3)),
        Ev(4, 22, "MT1", TimeSpan.FromMinutes(4)),
        Ev(5, 22, "MT1", TimeSpan.FromMinutes(5)),
        Ev(6, 22, "MT1", TimeSpan.FromMinutes(6)),
        Ev(7, 23, "MT1", TimeSpan.FromMinutes(7)));
    ctx.SaveChanges();

    var svc = new PlayerStatsService(ctx, new StatEventClassifier());
    var dto = await svc.GetPlayerGlobalStatsAsync(1, new StatsQueryOptionsDto(), CancellationToken.None);

    Assert.NotNull(dto);
    Assert.Equal(2, dto!.CounterCount);
    Assert.Equal(1, dto.ForcedPassageCount);
    Assert.Equal(3, dto.PenaltiesWonCount);
    Assert.Equal(1, dto.PenaltySaveCount);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test C:\Users\donovan.bierque\source\repos\ouicelino26\HandballManagerAPI\HandballManagerAPI.Tests --filter "FullyQualifiedName~GlobalStats_Exposes_Counter"`
Expected: échec de **compilation** — les 4 propriétés n'existent pas sur `PlayerGlobalStatsDto`.

- [ ] **Step 3: Ajouter les 4 propriétés à `PlayerGlobalStatsDto`**

Dans `AnalyticsDtos.cs`, après `GoalkeeperSaveRate` et avant le bloc `GoalSharePct`. Quatre `public int { get; set; }` dans le style des compteurs voisins, avec un commentaire d'une ligne seulement sur `ForcedPassageCount` (le piège de nommage ci-dessus).

- [ ] **Step 4: Affecter les 4 propriétés dans `ToGlobalDto`**

Dans l'initialiseur d'objet de `PlayerStatsService.ToGlobalDto`, selon le tableau de mapping. Aucune transformation : affectation directe.

- [ ] **Step 5: Run test to verify it passes**

Run: `dotnet test C:\Users\donovan.bierque\source\repos\ouicelino26\HandballManagerAPI\HandballManagerAPI.Tests --filter "FullyQualifiedName~GlobalStats_Exposes_Counter"`
Expected: PASS

- [ ] **Step 6: Vérifier la non-régression de la suite API**

Run: `dotnet test C:\Users\donovan.bierque\source\repos\ouicelino26\HandballManagerAPI\HandballManagerAPI.Tests`
Expected: PASS, et rapporter tout nouvel avertissement de compilation.

- [ ] **Step 7: Commit (deux dépôts)**

```bash
git -C "C:/Users/donovan.bierque/source/repos/ouicelino26/HandballManagerCore" add HandballManagerCore/HandballManagerCore/DTO/AnalyticsDtos.cs
git -C "C:/Users/donovan.bierque/source/repos/ouicelino26/HandballManagerCore" commit -m "feat(dto): expose counters, forced passages, penalties won and penalty saves on PlayerGlobalStatsDto"
git -C "C:/Users/donovan.bierque/source/repos/ouicelino26/HandballManagerAPI" add HandballManagerAPI/Analytics/PlayerStatsService.cs HandballManagerAPI.Tests/B2AnalyticsTests.cs
git -C "C:/Users/donovan.bierque/source/repos/ouicelino26/HandballManagerAPI" commit -m "feat(analytics): populate the four new global stat counters"
```

---

### Task 2: Établir et documenter la procédure de déploiement de l'API

Cette tâche existe parce que **la procédure n'est pas reproductible depuis les dépôts** : il n'y a aucun script de déploiement de l'API (`Upload-Release.ps1` ne traite que les artefacts clients Windows/Android), aucun `dotnet publish` tracé, aucune unité systemd versionnée, et `handwstzat/docs/architecture/06-CI-CD-AND-RELEASES.md:28` note explicitement « Déploiement API/Web : script reproductible non trouvé ». Déployer sans lever ces inconnues risquerait d'écraser l'`appsettings.json` de production, dont la copie du dépôt a une chaîne de connexion et un secret JWT **vides**.

**Files:**
- Create: `C:\Users\donovan.bierque\source\repos\ouicelino26\HandballManagerAPI\docs\foundation\API-DEPLOYMENT-RUNBOOK.md`

**Interfaces:**
- Produces : le runbook consommé par la Tâche 3 — chemin de release, mécanisme de bascule, commande de publication, provenance de l'`appsettings.json`, variable `APP_GIT_COMMIT_SHA`.

Motif de connexion relevé dans `scripts/release/Backup-MySql.ps1:54-70` et `Deploy-MySqlMigrations.ps1:71-97` :
`ssh -o BatchMode=yes -i <key> opc@<host> "<cmd>"` et `scp -o BatchMode=yes -i <key> <src> opc@<host>:<dst>`.
Clé : `C:\Users\donovan.bierque\Desktop\ssh\ssh-key-2025-11-21.key`. Hôte : `handballwstat.ddnsfree.com`.

- [ ] **Step 1: Reconnaissance serveur en lecture seule**

Six commandes, **aucune écriture, aucun redémarrage**. Ne pas afficher le contenu des secrets : pour l'`appsettings.json`, ne relever que le chemin, la taille et la date.

```bash
KEY="C:/Users/donovan.bierque/Desktop/ssh/ssh-key-2025-11-21.key"
H="opc@handballwstat.ddnsfree.com"
ssh -o BatchMode=yes -i "$KEY" "$H" "systemctl cat handapi.service"
ssh -o BatchMode=yes -i "$KEY" "$H" "ls -la /home/opc/api/application/releases/"
ssh -o BatchMode=yes -i "$KEY" "$H" "ls -la /home/opc/api/application/ /home/opc/api/publish/ 2>&1 | head -40"
ssh -o BatchMode=yes -i "$KEY" "$H" "systemctl show handapi.service -p Environment -p ExecStart -p WorkingDirectory"
ssh -o BatchMode=yes -i "$KEY" "$H" "stat -c '%n %s %y' /home/opc/api/publish/appsettings.json /home/opc/api/application/releases/*/appsettings.json 2>&1"
ssh -o BatchMode=yes -i "$KEY" "$H" "sudo -n -l 2>&1 | head -20"
ssh -o BatchMode=yes -i "$KEY" "$H" "dotnet --list-runtimes"
```

Expected: la sortie de `systemctl cat` montre `ExecStart`, `WorkingDirectory` et les `Environment=`, ce qui tranche la question symlink vs unité réécrite par release.

- [ ] **Step 2: Écrire le runbook à partir de la sortie réelle**

Le document répond à six questions, **chaque réponse citant la commande qui l'établit** — aucune supposition :
1. Chemin de la release courante et mécanisme de bascule (symlink ou unité réécrite).
2. Commande de publication .NET (framework-dependent, `net8.0`, sans RID — confirmé par `publish-deploy/HandballManagerAPI.runtimeconfig.json`).
3. Méthode de copie des binaires.
4. Provenance de l'`appsettings.json` de production et **comment la publication ne doit pas l'écraser**.
5. `APP_GIT_COMMIT_SHA` : défini ou non, et s'il faut le mettre à jour — `SystemVersionService.cs:22` le lit, donc sans mise à jour `GET /api/system/version` renverrait l'ancien SHA et le health check ne prouverait rien.
6. Séquence de rollback (les releases précédentes sont conservées, cf. `RELEASE_GATE_REPORT.md:101-126`).

- [ ] **Step 3: Vérifier que le runbook est exécutable**

Relire le document en se demandant : un opérateur qui ne connaît pas le serveur peut-il déployer et revenir en arrière en ne lisant que ça ? Toute réponse encore inconnue est écrite comme **inconnue et bloquante**, pas comblée par une hypothèse.

- [ ] **Step 4: Commit**

```bash
git -C "C:/Users/donovan.bierque/source/repos/ouicelino26/HandballManagerAPI" add docs/foundation/API-DEPLOYMENT-RUNBOOK.md
git -C "C:/Users/donovan.bierque/source/repos/ouicelino26/HandballManagerAPI" commit -m "docs(ops): capture the actual API deployment procedure from the live server"
```

---

### Task 3: Publier et déployer l'API en production

**STOP — cette tâche modifie la production.** Elle ne démarre que si la Tâche 2 n'a laissé aucune inconnue bloquante et si les Tâches 1 et 2 sont commitées. Si le runbook contient une inconnue, remonter au propriétaire du produit au lieu de deviner.

**Files:** aucun fichier du dépôt modifié (publication + copie).

- [ ] **Step 1: Publier localement**

Run: `dotnet publish "C:/Users/donovan.bierque/source/repos/ouicelino26/HandballManagerAPI/HandballManagerAPI/HandballManagerAPI.csproj" -c Release -o "C:/tmp/handapi-publish-<sha7>"`
Expected: succès, et `HandballManagerCore.dll` présent dans la sortie — c'est ainsi que le changement de DTO du dépôt Core arrive sur le serveur.

- [ ] **Step 2: Retirer l'appsettings de la sortie de publication**

Supprimer `appsettings.json` (et tout `appsettings.*.json`) du dossier publié avant copie, **sauf** si la Tâche 2 a établi que le serveur le prend ailleurs. La copie du dépôt a une chaîne de connexion et un secret JWT vides : l'envoyer couperait l'API.
Expected: `ls` du dossier publié ne montre plus aucun `appsettings*.json`.

- [ ] **Step 3: Copier vers un nouveau répertoire de release**

Suivre le runbook. La release va dans un **nouveau** répertoire nommé d'après le sha7 du commit API, sans toucher aux précédents — c'est ce qui rend le rollback possible.
Expected: le nouveau répertoire existe sur le serveur et sa taille correspond à la sortie locale.

- [ ] **Step 4: Basculer et redémarrer le service**

Appliquer le mécanisme de bascule établi en Tâche 2, en mettant à jour `APP_GIT_COMMIT_SHA` au nouveau sha7, puis redémarrer **uniquement** `handapi.service`.
Expected: `systemctl is-active handapi` renvoie `active`, et `journalctl -u handapi -n 50` ne montre aucune exception au démarrage.

- [ ] **Step 5: Health check et vérification fonctionnelle**

```bash
curl -s https://handballwstat.ddnsfree.com/api/system/version
```
Expected: `200`, et le commit renvoyé est le **nouveau** sha7 (sinon la bascule ou `APP_GIT_COMMIT_SHA` a échoué).

Puis vérifier que les 4 champs sont réellement sérialisés : appeler `api/Stats/legends` avec un jeton valide et confirmer la présence de `counterCount`, `forcedPassageCount`, `penaltiesWonCount`, `penaltySaveCount` dans la réponse JSON. C'est le seul test qui prouve que la chaîne complète fonctionne.

- [ ] **Step 6: En cas d'échec, rollback**

Appliquer la séquence de rollback du runbook : repointer vers la release précédente, redémarrer le service, refaire le health check. Rapporter l'échec réel ; ne pas réessayer en boucle.

---

## Phase 2 — Client : logique extraite et testable

### Task 4: `LegendsBoardBuilder` — catégories, classements, jauges

**Files:**
- Create: `C:\Users\donovan.bierque\source\repos\ouicelino26\handwstzat\Models\Analytics\LegendsBoardBuilder.cs`
- Create: `C:\Users\donovan.bierque\source\repos\ouicelino26\handwstzat\HandWStat.Tests\Unit\LegendsBoardBuilderTests.cs`

**Interfaces:**
- Consumes : `PlayerGlobalStatsDto` (client), `AnalyticsQualityPolicy.EvaluateTier` / `.ShouldShow` depuis `HandWStat.Services.Analytics`.
- Produces — les types que les Tâches 5 à 11 utilisent :

```csharp
namespace HandWStat.Models.Analytics;

public enum LegendsCategory { Scorers, Assists, Defense, Goalkeepers }

public sealed record LegendsMetricChip(string Label, string Value);

public sealed record LegendsRankingRow(
    int Rank,
    PlayerGlobalStatsDto Player,
    int Value,
    double GaugeRatio,
    IReadOnlyList<LegendsMetricChip> Context);

public sealed record LegendsCategoryBoard(
    LegendsCategory Category,
    string Label,
    string Unit,
    PlayerGlobalStatsDto? Champion,
    int ChampionValue,
    IReadOnlyList<LegendsRankingRow> Rows);

public sealed record LegendsTheLegend(
    PlayerGlobalStatsDto Player,
    LegendsCategory Category,
    int Value,
    string Unit,
    double DominanceRatio,
    IReadOnlyList<LegendsMetricChip> Context);

public sealed record LegendsRecord(
    string Label,
    string Value,
    string Unit,
    string Holder,
    string Context);

public sealed record LegendsBoard(
    LegendsTheLegend? TheLegend,
    IReadOnlyList<PlayerGlobalStatsDto> Podium,
    IReadOnlyDictionary<LegendsCategory, LegendsCategoryBoard> Categories,
    IReadOnlyList<LegendsRecord> Records,
    int AthleteCount,
    int TotalGoals,
    int TotalMatches);

public static class LegendsBoardBuilder
{
    public const int WallSize = 20;
    public const int MinShotSample = 20;
    public const int MinShotsFacedSample = 20;
    public const int MinCategorySize = 5;

    public static LegendsBoard Build(IReadOnlyList<PlayerGlobalStatsDto> players);
}
```

Les huit types sont **tous déclarés dans cette tâche** pour que le fichier compile. `TheLegend`
est laissé à `null` et `Records` vide ; les Tâches 5 et 6 les remplissent.

`AthleteCount`, `TotalGoals` et `TotalMatches` alimentent le Hero, qui calcule aujourd'hui ces
sommes en LINQ inline dans le template (`Legends.razor:34-45`).

Métriques de tri — **inchangées**, et périmètre de position conservé à l'identique de `Legends.razor.cs:77-99` :

| Catégorie | Libellé | Unité | Tri | Périmètre |
|---|---|---|---|---|
| `Scorers` | Buteuses | buts | `TotalGoals` | hors gardiennes |
| `Assists` | Passeuses | passes | `AssistCount` | toutes |
| `Defense` | Défenseuses | interceptions | `InterceptionCount` | hors gardiennes |
| `Goalkeepers` | Gardiennes | arrêts | `SaveCount` | gardiennes uniquement |

Bandes de contexte (valeurs à zéro omises ; les taux passent par la politique de qualité en contexte `Rankings` et valent `—` si non retenus) :

| Catégorie | Chips |
|---|---|
| `Scorers` | `PenaltyGoalCount` « buts 7m » · `PenaltiesWonCount` « 7m obtenus » · `ShotSuccessRate` « réussite » (`MinShotSample`, dénominateur `ShotAttempts`) |
| `Assists` | `TotalGoals` « buts » · `PenaltiesWonCount` « 7m obtenus » |
| `Defense` | `CounterCount` « contres » · `ForcedPassageCount` « PF provoqués » |
| `Goalkeepers` | `GoalkeeperSaveRate` « arrêts » (`MinShotsFacedSample`, dénominateur `ShotsFaced`) · `PenaltySaveCount` « arrêts 7m » |

- [ ] **Step 1: Write the failing tests**

```csharp
public class LegendsBoardBuilderTests
{
    // helper: MakePlayer(id, name, isGoalkeeper: false, goals: 0, assists: 0, interceptions: 0,
    //                    saves: 0, counters: 0, forcedPassages: 0, penaltiesWon: 0,
    //                    penaltySaves: 0, penaltyGoals: 0, shotAttempts: 0, shotsFaced: 0,
    //                    matches: 0, seasons: 0)

    [Fact] public void Build_EmptyList_ReturnsEmptyBoard_WithoutThrowing();
    [Fact] public void Build_Scorers_OrderedByTotalGoals_Descending();
    [Fact] public void Build_Scorers_ExcludesGoalkeepers();
    [Fact] public void Build_Goalkeepers_OnlyGoalkeepers_OrderedBySaveCount();
    [Fact] public void Build_Defense_SortedByInterceptions_NotByDefensiveComposite();
    [Fact] public void Build_Wall_CappedAt_WallSize();
    [Fact] public void Build_GaugeRatio_IsOne_ForLeader_AndProportional_ForOthers();
    [Fact] public void Build_GaugeRatio_IsZero_WhenLeaderValueIsZero();          // Review Focus 2
    [Fact] public void Build_EqualValues_OrderedDeterministically_ByPlayerId();   // Review Focus 5
    [Fact] public void Build_ContextChips_OmitZeroValuedMetrics();
    [Fact] public void Build_ContextChips_IncludeCountersAndForcedPassages_OnDefense();
    [Fact] public void Build_ShotSuccessRateChip_ShowsDash_BelowMinShotSample();
    [Fact] public void Build_Champion_IsNull_WhenCategoryHasNoPlayers();
    [Fact] public void Build_HeroTotals_SumGoalsAndMatches_AcrossAllPlayers();
}
```

Assertions à pinner : `GaugeRatio` du leader `== 1.0` ; une joueuse à 61 buts face à un leader à 143 donne `0.4266` à 4 décimales ; leader à 0 ⇒ ratio `0.0` pour tout le monde ; à valeur égale, `PlayerId` croissant ; `MinShotSample` référencé par la constante, jamais écrit `20`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~LegendsBoardBuilderTests"`
Expected: échec de compilation — `LegendsBoardBuilder` n'existe pas.

- [ ] **Step 3: Implémenter `LegendsBoardBuilder.Build`**

Un seul parcours par catégorie. Le tri porte la clé métier puis `PlayerId` croissant comme départage déterministe. `GaugeRatio` vaut `0.0` quand la valeur du leader est nulle, jamais une division. `TheLegend` reste `null` et `Records` vide — Tâches 5 et 6.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~LegendsBoardBuilderTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add Models/Analytics/LegendsBoardBuilder.cs HandWStat.Tests/Unit/LegendsBoardBuilderTests.cs
git commit -m "feat(legends): extract rankings, gauges and context chips into a testable builder"
```

---

### Task 5: Sélection de The Legend par dominance

**Files:**
- Modify: `Models/Analytics/LegendsBoardBuilder.cs`
- Modify: `HandWStat.Tests/Unit/LegendsBoardBuilderTests.cs`

**Interfaces:**
- Consumes : `LegendsTheLegend`, déjà déclaré en Tâche 4. Cette tâche n'ajoute aucun type, elle
  remplit `LegendsBoard.TheLegend`.

Règle (spec §7.3) : pour chaque catégorie, `dominance = valeur du leader / médiane des valeurs des joueuses qualifiées` (qualifiée = valeur > 0 dans cette catégorie). Catégorie écartée si moins de `MinCategorySize` qualifiées ou si la médiane est nulle. The Legend = la plus forte dominance ; à égalité, la plus grande valeur brute puis `PlayerId` croissant. Si aucune catégorie n'est qualifiée, repli sur la meilleure buteuse (comportement actuel).

Bande de contexte : joueuse de champ → matchs · saisons · passes · buts 7m · 7m obtenus ; gardienne → matchs · saisons · % d'arrêts · arrêts 7m. Zéros omis, maximum 5 chips.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void TheLegend_PicksHighestDominance_AcrossCategories();
[Fact] public void TheLegend_CanBeAGoalkeeper();
[Fact] public void TheLegend_GoalkeeperContext_UsesSavesAndPenaltySaves();
[Fact] public void TheLegend_SkipsCategory_BelowMinCategorySize();          // Review Focus 3
[Fact] public void TheLegend_SkipsCategory_WhenMedianIsZero();              // Review Focus 3
[Fact] public void TheLegend_FallsBackToTopScorer_WhenNoCategoryQualifies();
[Fact] public void TheLegend_IsNull_WhenNoPlayers();
[Fact] public void TheLegend_TieOnDominance_BrokenByRawValueThenPlayerId();
```

Le test gardienne doit construire un jeu où la gardienne gagne **par dominance mais pas en valeur brute** — sinon il passerait aussi avec un cumul naïf et ne prouverait rien.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~LegendsBoardBuilderTests.TheLegend"`
Expected: FAIL — `TheLegend` est `null`.

- [ ] **Step 3: Implémenter la sélection par dominance**

Médiane sur la liste triée des valeurs qualifiées (moyenne des deux valeurs centrales si l'effectif est pair).

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~LegendsBoardBuilderTests.TheLegend"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add Models/Analytics/LegendsBoardBuilder.cs HandWStat.Tests/Unit/LegendsBoardBuilderTests.cs
git commit -m "feat(legends): select The Legend by in-category dominance, opening the slot to goalkeepers"
```

---

### Task 6: Record Book

**Files:**
- Modify: `Models/Analytics/LegendsBoardBuilder.cs`
- Modify: `HandWStat.Tests/Unit/LegendsBoardBuilderTests.cs`

**Interfaces:**
- Consumes : `LegendsRecord`, déjà déclaré en Tâche 4. Cette tâche remplit `LegendsBoard.Records`.

Neuf cartes, dans cet ordre, chacune omise si son détenteur est absent ou si la valeur est nulle. Le périmètre gardiennes suit la carte existante la plus proche (spec §7.7) :

| Libellé | Valeur | Périmètre |
|---|---|---|
| Buteuse record | `TotalGoals` | hors gardiennes |
| Passeuse record | `AssistCount` | toutes |
| Défenseuse record | `InterceptionCount` | hors gardiennes |
| Gardienne record | `SaveCount` | gardiennes |
| Plus de matchs | `MatchesPlayed` | toutes |
| Longévité record | `SeasonsPlayed` | toutes |
| Record de contres | `CounterCount` | hors gardiennes |
| Record de 7m obtenus | `PenaltiesWonCount` | toutes |
| Record d'arrêts 7m | `PenaltySaveCount` | gardiennes |

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Records_IncludeTheThreeNewCategories();
[Fact] public void Records_CounterRecord_ExcludesGoalkeepers();
[Fact] public void Records_PenaltiesWonRecord_IncludesGoalkeepers();
[Fact] public void Records_PenaltySaveRecord_OnlyGoalkeepers();
[Fact] public void Records_OmitCard_WhenRecordValueIsZero();
[Fact] public void Records_LegacyPayload_AllNewCountersZero_YieldsOnlyTheSixOriginalCards();  // Review Focus 4
[Fact] public void Records_GoalkeeperSaveRate_ShowsDash_BelowMinShotsFacedSample();
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~LegendsBoardBuilderTests.Records"`
Expected: FAIL — `Records` est vide.

- [ ] **Step 3: Implémenter la construction des records**

Un seul parcours par record, selon le tableau. Les libellés et unités sont ceux du tableau, à reprendre mot pour mot.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test HandWStat.Tests --filter "FullyQualifiedName~LegendsBoardBuilderTests.Records"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add Models/Analytics/LegendsBoardBuilder.cs HandWStat.Tests/Unit/LegendsBoardBuilderTests.cs
git commit -m "feat(legends): build the record book in the builder, adding counters, penalties won and penalty saves"
```

---

### Task 7: Brancher `LegendsBase` sur le builder

**Files:**
- Modify: `Components/Pages/Legends.razor.cs:27-130`
- Modify: `Models/Contracts/ApiContracts.cs:86-116`

**Interfaces:**
- Consumes : `LegendsBoardBuilder.Build`.
- Produces : `protected LegendsBoard? Board`, `protected LegendsCategory ActiveCategory`, `protected void SetCategory(LegendsCategory)` — consommés par le template en Tâches 8 à 10.

Ce qui disparaît : `_topLegend`, `_podiumScorers`, `_wallPlayers`, `_activeList`, `RebuildCache`, `RebuildSectionCache`, `ActiveColumnDef`, et les propriétés `TopLegend` / `PodiumScorers` / `WallPlayers` / `ActiveList`.

`ActiveList` est du code mort : la propriété n'est référencée ni par `Legends.razor` (qui n'utilise que `WallPlayers` et `ActiveColumnDef`) ni par aucune classe dérivée, et elle recopiait toute la liste triée à chaque changement d'onglet. Avant suppression, confirmer par `grep -rn "ActiveList" --include=*.razor --include=*.cs` que le seul résultat est sa définition.

- [ ] **Step 1: Ajouter les 4 propriétés à la copie client du DTO**

Dans `ApiContracts.cs`, mêmes noms et types qu'en Tâche 1 : `CounterCount`, `ForcedPassageCount`, `PenaltiesWonCount`, `PenaltySaveCount`. Un nom qui diverge casse silencieusement la désérialisation — le champ resterait à 0 sans erreur.

- [ ] **Step 2: Vérifier que `ActiveList` est bien mort**

Run: `grep -rn "ActiveList" --include=*.razor --include=*.cs .`
Expected: un seul résultat, sa définition dans `Legends.razor.cs`.

- [ ] **Step 3: Remplacer l'état interne de `LegendsBase`**

`Board` est calculé une fois après l'affectation de `Snapshot` ; `SetCategory` ne fait plus que changer `ActiveCategory` et `StateHasChanged()` — plus aucun recalcul LINQ au changement d'onglet. Conserver tel quel le reste : injections, `OnInitializedAsync`, `LoadAsync`, gestion du 401, `GetInitials`, `Dispose`.

- [ ] **Step 4: Compiler**

Run: `dotnet build HandWStat.Tests/HandWStat.Tests.csproj`
Expected: le template ne compile pas encore (il référence les anciennes propriétés) — c'est attendu, la Tâche 8 l'enchaîne. Vérifier que les erreurs ne portent **que** sur `Legends.razor`.

- [ ] **Step 5: Commit**

```bash
git add Models/Contracts/ApiContracts.cs Components/Pages/Legends.razor.cs
git commit -m "refactor(legends): delegate page state to LegendsBoardBuilder and drop the unused ActiveList"
```

---

## Phase 3 — Client : interface

Aucune de ces tâches n'a de test automatisé : le projet n'a pas bUnit et l'application est un hôte MAUI, donc **il n'y a pas de validation visuelle automatisable** (pas de serveur de dev ; le MCP Playwright est hors service). La vérification de chaque tâche est donc : compilation propre, relecture du balisage et du CSS, et validation visuelle finale par le propriétaire du produit. Ne jamais annoncer un rendu conforme sans l'avoir vu.

### Task 8: Onglets devenus cartes, avec motif ARIA complet

**Files:**
- Modify: `Components/Pages/Legends.razor:160-219`
- Modify: `Components/Pages/Legends.razor.css:495-542`

**Interfaces:**
- Consumes : `Board.Categories`, `ActiveCategory`, `SetCategory`.

Chaque carte porte le libellé de catégorie, le nom de la championne et son chiffre-clé. Championne absente ⇒ les deux lignes d'aperçu sont remplacées par un tiret cadratin, la carte restant présente et activable. L'accent `--signal-500` marque l'onglet actif.

- [ ] **Step 1: Remplacer la tab-bar par les cartes**

`role="tablist"` sur le conteneur ; chaque carte est un `<button role="tab">` avec `aria-selected`, `aria-controls` pointant l'id du panneau, et `tabindex` à `0` si active sinon `-1`. Le Wall reçoit `id`, `role="tabpanel"` et `aria-labelledby`.

- [ ] **Step 2: Ajouter la navigation aux flèches**

Gauche/droite déplacent la sélection et le focus en bouclant aux extrémités ; Home et Fin vont aux extrêmes. Le gestionnaire vit dans `LegendsBase`.

- [ ] **Step 3: Styler les cartes**

Grille de 4 colonnes, repli en défilement horizontal sous 768 px. `:focus-visible` visible sur la carte entière. Transitions couvertes par le bloc `prefers-reduced-motion` existant.

- [ ] **Step 4: Compiler**

Run: `dotnet build HandWStat.Tests/HandWStat.Tests.csproj`
Expected: PASS, sans nouvel avertissement.

- [ ] **Step 5: Relire l'accessibilité**

Vérifier sur le balisage rendu : un seul `aria-selected="true"`, chaque `aria-controls` résout vers un id existant, un seul `tabindex="0"` parmi les onglets.

- [ ] **Step 6: Commit**

```bash
git add Components/Pages/Legends.razor Components/Pages/Legends.razor.css Components/Pages/Legends.razor.cs
git commit -m "feat(legends): turn the wall tabs into preview cards with a complete ARIA tabs pattern"
```

---

### Task 9: Lignes du Wall — avatar, chips de contexte, jauge

**Files:**
- Modify: `Components/Pages/Legends.razor` (bloc `.legend-wall`)
- Modify: `Components/Pages/Legends.razor.css:544-659`

**Interfaces:**
- Consumes : `LegendsRankingRow` (`Rank`, `Player`, `Value`, `GaugeRatio`, `Context`), `PlayerPhotoAssetResolver.Resolve`, `GetInitials`.

La couverture photo des joueuses historiques est **partielle** : le repli en initiales est un état courant, à soigner au même niveau que la photo (monogramme lisible, fond intégré à la carte, pas d'effet de case vide).

- [ ] **Step 1: Ajouter l'avatar et les chips**

Avatar résolu par `PlayerPhotoAssetResolver.Resolve(player.PlayerPhoto, player.PlayerId, player.FullName, player.TeamName)`, initiales en repli. Les chips se rendent depuis `row.Context` sans logique dans le template — la décision de masquage est déjà prise par le builder.

- [ ] **Step 2: Ajouter la jauge**

Remplissage horizontal en fond de carte, largeur pilotée par `row.GaugeRatio`, derrière le contenu et `aria-hidden`. La valeur chiffrée reste la source d'information accessible.

- [ ] **Step 3: Reprendre la grille de ligne**

La grille passe à 5 colonnes (rang · avatar · identité · métrique · contexte). Sous 768 px, la colonne contexte est masquée comme aujourd'hui ; les chips restent visibles car ils portent les nouvelles stats.

- [ ] **Step 4: Compiler**

Run: `dotnet build HandWStat.Tests/HandWStat.Tests.csproj`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add Components/Pages/Legends.razor Components/Pages/Legends.razor.css
git commit -m "feat(legends): add avatars, context chips and proportional gauges to wall rows"
```

---

### Task 10: Hero, The Legend, Podium et Record Book

**Files:**
- Modify: `Components/Pages/Legends.razor:26-158` et bloc `.legend-records-section`
- Modify: `Components/Pages/Legends.razor.css` (sections 2, 3 et 5)

**Interfaces:**
- Consumes : `Board.AthleteCount`, `Board.TotalGoals`, `Board.TotalMatches`, `Board.TheLegend`,
  `Board.Podium`, `Board.Records`.

- [ ] **Step 1: Brancher le Hero sur le board**

Remplacer les trois sommes LINQ inline (`Legends.razor:34-45`) par `Board.AthleteCount`,
`Board.TotalGoals` et `Board.TotalMatches`. Structure et libellés inchangés : la spec §7.2 ne
demande aucun changement visuel sur cette section.

- [ ] **Step 2: Brancher The Legend sur `Board.TheLegend`**

La métrique principale et l'unité viennent du record, ce qui rend enfin le branchement gardienne atteignable. La bande de contexte se rend depuis `Context`. Ajouter la mention de dominance (par exemple « 2,4× la médiane des buteuses »). Les tokens `--paper-*` restent cantonnés ici.

- [ ] **Step 3: Ajouter les photos au podium**

Petit avatar au-dessus du médaillon, même résolution et même repli qu'en Tâche 9.

- [ ] **Step 4: Rendre les records depuis `Board.Records`**

Remplacer les six blocs LINQ inline (`Legends.razor:227-307`) par une boucle sur `Board.Records`. La grille `auto-fill minmax(15rem, 1fr)` absorbe neuf cartes sans changement.

- [ ] **Step 5: Compiler**

Run: `dotnet build HandWStat.Tests/HandWStat.Tests.csproj`
Expected: PASS, et plus aucun LINQ de calcul dans le template.

- [ ] **Step 6: Commit**

```bash
git add Components/Pages/Legends.razor Components/Pages/Legends.razor.css
git commit -m "feat(legends): render hero totals, The Legend dominance, podium photos and the extended record book"
```

---

### Task 11: Passe responsive, mouvement et accessibilité

**Files:**
- Modify: `Components/Pages/Legends.razor.css` (blocs responsive et `prefers-reduced-motion`)

- [ ] **Step 1: Reprendre les quatre breakpoints**

900 / 768 / 480 / 380 px : vérifier que cartes d'onglets, avatars, chips et jauges tiennent à chaque palier, en particulier à 375 px de large.

- [ ] **Step 2: Ajouter l'entrée échelonnée**

Décalage de quelques dizaines de millisecondes par ligne du Wall, plafonné pour que la 20e ligne n'attende pas, plus l'animation de remplissage des jauges.

- [ ] **Step 3: Étendre le bloc `prefers-reduced-motion`**

Tous les nouveaux sélecteurs animés y figurent : entrée échelonnée et remplissage de jauge neutralisés.

- [ ] **Step 4: Compiler et relire**

Run: `dotnet build HandWStat.Tests/HandWStat.Tests.csproj`
Expected: PASS. Relire que chaque sélecteur animé ajouté en Tâches 8 à 10 apparaît bien dans le bloc de mouvement réduit.

- [ ] **Step 5: Commit**

```bash
git add Components/Pages/Legends.razor.css
git commit -m "style(legends): responsive pass, staggered entrance and reduced-motion coverage"
```

---

### Task 12: Vérification de branche

- [ ] **Step 1: Suite complète**

Run: `dotnet test HandWStat.Tests`
Expected: PASS. Rapporter le nombre de tests et tout avertissement nouveau.

- [ ] **Step 2: Compilation du client**

Run: `dotnet build HandWStat.csproj -f net10.0-windows10.0.19041.0`
Expected: PASS, sans nouvel avertissement.

- [ ] **Step 3: Rapport final honnête**

Lister explicitement ce qui **n'a pas** été vérifié : le rendu visuel, le responsive réel et l'accessibilité au clavier dans l'application, puisqu'aucun navigateur n'est pilotable ici. Demander la validation visuelle au propriétaire du produit en nommant les points à regarder : cartes d'onglets, repli en initiales, jauges, mention de dominance, et largeur 375 px.
