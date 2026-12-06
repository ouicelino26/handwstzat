# Filtres multi-sélection + filtre mois — Design

Date : 2026-12-05
Demandeur : Donovan BIERQUE
Statut : en attente de validation

> Révision 2. La première version a été relue contre le code réel : sept
> affirmations étaient fausses. Les corrections sont intégrées et signalées
> (§5.2, §5.3, §5.6). La taille réelle du chantier est plus grande que
> l'estimation initiale.

---

## 1. Intention et pourquoi

Aujourd'hui chaque filtre de HandWStat est mono-valeur : on analyse une saison,
une équipe, un poste, une journée. Dès qu'une question porte sur plusieurs
valeurs — « les ailières gauches ET les arrières gauches », « la saison dernière
ET celle-ci », « ALBI ET METZ » — il faut faire plusieurs passages et recomposer
les chiffres à la main, hors de l'outil.

L'objectif est de rendre chaque dimension de filtre multi-sélection, et d'ajouter
une dimension temporelle intermédiaire qui manque : le mois. Entre la saison
(trop large) et la journée (trop fine), le mois est la granularité naturelle pour
parler de forme récente et de passages à vide.

Une sélection multiple produit **un seul périmètre cumulé** : sélectionner deux
saisons donne les totaux combinés des deux, pas deux colonnes. C'est le sens
habituel d'un filtre, et cela laisse intacte la forme de toutes les pages.

---

## 2. Objectifs

1. Les six dimensions de filtre deviennent multi-sélection : **Compétition,
   Équipe, Poste, Saison, Journée, Mois**.
2. Le filtre **Mois** existe sur toutes les pages concernées.
3. Les statistiques renvoyées par l'API respectent réellement la sélection
   multiple — pas seulement les listes filtrées en mémoire.
4. Une sélection multiple est **cumulée** : un seul jeu de chiffres, calculé sur
   l'union des valeurs sélectionnées.
5. L'UI est en **puces cliquables** pour les six dimensions.
6. Les clients déjà déployés continuent de fonctionner sans mise à jour.

## 3. Non-objectifs

- **Pas de vue comparative par valeur.** Sélectionner deux saisons ne crée pas
  deux lignes/colonnes (choix explicite : ce serait une refonte de chaque tableau
  et graphe, pas un changement de filtre).
- **Pas de nouvelle dimension** au-delà du mois.
- **Pas de refonte visuelle** au-delà du passage en puces.
- **Pas de persistance** de la sélection entre deux lancements.
- **Pas de modification des sous-filtres locaux** des panneaux de détail
  (fenêtre Last5/Last10, résultat W/D/L, type d'attaque, onglets) : ils restent
  mono-valeur.
- **Pas de correction des bugs latents découverts** pendant l'analyse (§11), sauf
  celui qui tombe directement dans le chemin modifié.

## 4. Anti-objectifs

Ce qui ferait de ce chantier un échec même s'il « marche » :

- **Des chiffres faux.** Si cumuler deux saisons produit une moyenne de moyennes
  ou un pourcentage additionné, le résultat est pire qu'avant : silencieusement
  faux.
- **Une cohorte de percentiles incohérente.** Comparer un total cumulé sur deux
  saisons à une cohorte calculée sur une seule produit un percentile qui a l'air
  normal et ne veut rien dire. C'est le risque le plus sournois du chantier
  (§7.6).
- **Une barre de filtres qui mange l'écran.** Si la barre devient pénible, le
  gain de la multi-sélection est annulé.
- **Une régression de performance.** L'audit `018c4e8` a rendu des clauses
  sargables intentionnellement. Remplacer des `=` par des `IN (...)` ne doit pas
  reconduire des *full scans*.
- **Casser les clients déployés.**
- **Perdre du travail non commité.** Le working tree contient ~750 lignes non
  commitées, dont un prototype de filtre mois dans les fichiers mêmes que ce
  chantier réécrit (§8, étape 0).

---

## 5. Contraintes et état réel du code

### 5.1 Trois dépôts

| Dépôt | Rôle | Branche |
|---|---|---|
| **HandballManagerCore** | DTO de requête partagés (`DTO/AnalyticsDtos.cs`) | `feature/admin-product-completion-v1` |
| **HandballManagerAPI** | Contrôleurs + calcul des stats (MySQL / Pomelo 8.0.3) | `feature/admin-product-completion-v1` |
| **handwstzat** | Client Blazor/MAUI + sa **copie** du DTO | `fix/player-position-badges-v3` |

Le client ne référence pas Core : il duplique les DTO dans
`Models/Contracts/ApiContracts.cs`. Les deux copies doivent rester alignées.

### 5.2 Correction — où se trouve réellement l'entonnoir

La révision 1 affirmait que `StatsScopeNormalizer` était « le point de passage
obligatoire de toutes les requêtes ». **C'est faux.**

- `StatsController.cs` ne le référence **jamais**. Il n'est appelé qu'à trois
  endroits, tous dans les constructeurs de requête
  (`AnalyticsInfrastructure.cs:1060`, `:1203`, `:1269`).
- `NormalizedStatsScope` est **mort en production** : aucun code de prod ne le
  consomme, tous les chemins le replient immédiatement en DTO legacy via
  `Normalize()`. Seul un test l'utilise (`AnalyticsRulesTests.cs:64`).
- **Il n'existe aucun *model binder* CSV.** Chaque endpoint déclare des
  `[FromQuery]` scalaires et construit le DTO à la main. `playerIds` arrive en
  `string?` et est découpé par `ParseIds` (`StatsController.cs:973-986`).

Le vrai entonnoir est **`BuildOptions`** (`StatsController.cs:936-971`), utilisé
par **25 des 31 endpoints**. Les 6 autres ne construisent pas de périmètre mais
5 d'entre eux retombent dans `BuildEventsQuery` avec un périmètre synthétique,
donc la normalisation s'applique quand même.

**Conséquence pratique : chaque paramètre pluriel doit être ajouté aux 31
signatures d'endpoints**, en `string?` CSV. C'est le gros du travail mécanique,
et ce n'était pas dans l'estimation initiale.

Vrais contournements à connaître (requêtes qui ne voient jamais le normalizer) :
`PlayerStatsService.cs:89-94` (`GetLegendsAsync`, **aucun filtrage de périmètre
du tout**), `AnalyticsService.cs:587-609`, `MatchRunService.cs:26-28`.

### 5.3 Correction — qui porte vraiment le scope partagé côté client

La révision 1 désignait `GlobalScopeBar` comme point de bascule. **C'est du code
mort** : le composant n'est monté nulle part, `MainLayout` ne le référence pas.

Le vrai couplage est `AnalysisScopeSnapshot` (`Services/AnalysisScopeService.cs:3`) :

- **publié par six pages** — Dashboard (`Home.razor.cs:326`), Teams, Players,
  Matches, Compare, **PositionProfiles** ;
- **lu par Export** (`Models/Analytics/ExportModels.cs:164`).

Soit sept composants, pas cinq. **Décision de Donovan : PositionProfiles et
Export sont tous deux pleinement dans le périmètre.**

### 5.4 Le filtrage des stats est côté serveur

Les filtres partent en *query string* vers `api/Stats/*` et deviennent des
`.Where()` EF Core. Il n'y a **aucun cache** dans l'API (ni `IMemoryCache`, ni
`OutputCache`) : rien à invalider, mais rien n'amortit non plus une requête plus
large.

Les stats sont **matérialisées puis agrégées en C#** (`ToListAsync()` puis
`PlayerStatsAccumulator`). Audit de cumulation :

- Tous les taux sont calculés depuis **numérateurs et dénominateurs sommés**
  (`AnalyticsInfrastructure.cs:727-740`). `MatchesPlayed` est un `HashSet<int>`.
  **Cumuler saisons et équipes est mathématiquement sûr.**
- Le seul `.Average()` de l'API (`CohortAnalyticsService.cs:254`) est une moyenne
  de valeurs *par joueuse* dans une cohorte, pas une moyenne d'agrégats.
- **Aucune moyenne de moyennes.** L'anti-objectif n°1 est structurellement
  écarté. Le risque réel est ailleurs : les hypothèses de périmètre scalaire
  (§7.6).

### 5.5 Surface réellement modifiée

Mesure corrigée : **~42 lignes / 47 occurrences sur 7 fichiers** (et non 36 sur 4).

| Fichier | Nature |
|---|---|
| `Analytics/AnalyticsInfrastructure.cs` | 23 lignes — les 3 constructeurs de requête |
| `Analytics/AnalyticsExportService.cs` | 9 lignes (alias `opts.`), dont libellés et nom de fichier |
| `Analytics/PositionProfileService.cs` | 5 + `request.*` (`:80-88`, `:103-105`) |
| `Analytics/CohortAnalyticsService.cs` | `query.*` (`:71`), `CohortQuery` (`:15-16`) |
| `Analytics/AnalyticsService.cs` | `request.*` (`:307-319`) |
| `Analytics/StatsScopeNormalizer.cs` | 5 lignes |
| `Controllers/StatsController.cs` | `BuildOptions` + 31 signatures |

Plus **cinq implémentations distinctes de `CloneOptions`** qui recopient le
périmètre champ par champ : `AnalyticsService.cs:637`, `PlayerStatsService.cs:830`,
`SpatialStatsService.cs:351`, `LeagueAnalyticsService.cs:186`,
`AnalyticsExportService.cs:1219`. **Celle de l'export est déjà lessive** : elle
perd `PlayerIds`, `MatchId`, `AttackId`, `DefenseId`, `Trigger`, `ShootShade`.
Tout élargissement du périmètre doit passer par les cinq, sinon le périmètre est
silencieusement tronqué sur un chemin.

### 5.6 Correction — il n'y a pas de filet de sécurité

La révision 1 annonçait que des tests verts prouveraient la non-régression.
**Faux.** Toute la suite API tourne sur **EF Core InMemory**
(`HandballManagerAPI.Tests/TestInfrastructure.cs:25`). Des tests verts ne
prouvent **rien** sur la traduction SQL, la collation ou les plans d'exécution.
Le test MySQL réel existe mais est opt-in et non configuré
(`MySqlMigrationIntegrationTests.cs`).

- API : 23 fichiers de test, 327 `[Fact]`/`[Theory]`. 16 touchent un filtre, mais
  **4 seulement l'exercent via HTTP** (`StatsEndpointsTests`, `B1AnalyticsTests`,
  `B4AnalyticsTests`, `AdminProductCompletionTests`). Un seul test couvre le
  normalizer (`AnalyticsRulesTests.cs:61-78`).
- Client : **2 fichiers** touchent les catalogues de filtres (et non 5).
  `GetMonths` / `ParseMonthKey` ont **zéro couverture**.

**Conséquence : la validation réelle passe par la base de production en lecture
seule** (clé SSH fournie), avec `EXPLAIN` pour les plans. C'est le seul moyen de
tenir l'anti-objectif « régression de performance ». Les index nécessaires
existent (`IX_matchs_Date`, `(Season, Date)`, `(Season, Day, Date)`,
`(CompetitionId, Season, Day, Date)`), donc viser des clauses sargables est
atteignable.

### 5.7 Le déploiement de l'API n'est pas outillé

Signalé par la session voisine et à prendre en compte : il n'existe **aucune
procédure reproductible** de déploiement de l'API — pas de script
(`Upload-Release.ps1` ne traite que les artefacts clients), pas de `dotnet
publish` tracé, pas d'unité systemd versionnée, et les workflows GitHub ne font
que restore/build/test.
`handwstzat/docs/architecture/06-CI-CD-AND-RELEASES.md:28` le dit explicitement.

Piège associé : `HandballManagerAPI/appsettings.json`, **suivi par git**, a une
chaîne de connexion et un secret JWT **vides**. Publier ce fichier tel quel
couperait l'API.

Un runbook est en cours de rédaction par la session voisine
(`HandballManagerAPI/docs/foundation/API-DEPLOYMENT-RUNBOOK.md`). Ce chantier en
dépend pour l'étape de mise en production, mais pas pour le développement.

### 5.8 Accès

Clé SSH `C:\Users\donovan.bierque\Desktop\ssh\ssh-key-2025-11-21.key`, fournie
pour mettre à jour l'API et lire la base. Règles appliquées : **base en lecture
seule**, aucune écriture en production, **aucun déploiement sans accord explicite
au moment de le faire**.

---

## 6. Approches considérées

### A — Agrégation côté client (N appels, recomposition locale)

**Écarté.** Mathématiquement faux pour tout ce qui n'est pas un compteur : un
taux de réussite au tir n'est pas la moyenne de deux taux, un percentile encore
moins. L'API renvoie déjà des taux et des percentiles calculés — on produirait
des chiffres crédibles et faux. S'y ajoute un coût réseau multiplié par le
nombre de valeurs, sur des pages qui font déjà jusqu'à dix appels parallèles.

### B — Nouveaux endpoints `/multi` en parallèle de l'existant

**Écarté.** Doublerait 31 endpoints, donc la surface de test et de maintenance,
pour une sémantique identique. Les deux familles divergeraient à la première
correction de calcul.

### C — Extension des paramètres existants, entonnoir à deux étages ✅ retenue

On garde chaque paramètre scalaire et on ajoute son pluriel à côté (`teamId`
**et** `teamIds`). La fusion se fait en deux étages, puisqu'il n'y a pas un seul
point de passage (§5.2) :

1. **`BuildOptions`** (`StatsController.cs:936`) reçoit les deux formes, parse
   les CSV avec le `ParseIds` existant, et remplit les champs pluriels du DTO.
2. **`StatsScopeNormalizer`**, appelé par les trois constructeurs de requête,
   fusionne le scalaire résiduel dans la liste, dédoublonne, trie et normalise la
   casse.

En aval du normalizer, plus aucun code ne lit de scalaire.

**Pourquoi celle-là :**
- Les chiffres restent calculés en une seule requête, donc justes par
  construction : les taux sont recalculés depuis les numérateurs et
  dénominateurs cumulés, comme aujourd'hui (§5.4).
- La compatibilité ascendante est obtenue structurellement : un vieux client
  envoie `teamId=5`, le normalizer en fait `[5]`, le résultat est identique.
- Le motif existe déjà et est éprouvé : `PlayerIds.Count > 0` +
  `.Contains(...)`, aux trois constructeurs (`:1076`, `:1227`, `:1293`), rendu
  en `IN (...)` par Pomelo avant toute matérialisation.
- Pomelo 8.0.3 laisse le support des collections primitives désactivé par
  défaut : le `IN` est développé en paramètres, pas en `JSON_TABLE`. Pas de
  surprise de plan.

**Ce qu'elle coûte :** le DTO porte les deux formes pendant la transition, et
les 31 signatures doivent être élargies. Le champ scalaire est marqué
`[Obsolete]` côté client uniquement, pour éviter qu'un nouveau code l'utilise.

---

## 7. Conception

### 7.1 Contrat de requête — quatre types, pas un

Le périmètre est dupliqué dans quatre types de requête, dont trois contournent le
normalizer. Les quatre doivent être élargis :

| Type | Emplacement | Utilisé par |
|---|---|---|
| `StatsQueryOptionsDto` | Core `DTO/AnalyticsDtos.cs:3` | les 25 endpoints via `BuildOptions` |
| `ComparePlayersRequestDto` | Core `:369` | Compare, boards du Dashboard |
| `PositionProfileCompareRequestDto` | Core `:569` | PositionProfiles |
| `CohortQuery` | API `CohortAnalyticsService.cs:13` | radar de percentiles |

Champs ajoutés (mêmes noms partout, plus la copie client) :

```csharp
public List<int>    CompetitionIds { get; set; } = [];
public List<int>    TeamIds        { get; set; } = [];
public List<int>    PositionIds    { get; set; } = [];
public List<string> Seasons        { get; set; } = [];
public List<string> Days           { get; set; } = [];
public List<string> Months         { get; set; } = [];   // clés "YYYY-MM"
```

`Months` est une **vraie dimension**, pas une dérivation de `From`/`To`. Un
intervalle ne peut pas exprimer « janvier **ou** mars ». `From`/`To` sont
conservés pour les plages libres ; `Year` reste scalaire (il est dérivé).

**Quand `Months` et `From`/`To` arrivent ensemble, ils s'intersectent** (ce sont
deux filtres indépendants) — mon choix, cohérent avec le ET entre dimensions.

Sérialisation : `ApiQueryBuilder.FromStatsOptions` émet les pluriels en CSV via
`AddCsv`, comme `playerIds` →
`?teamIds=5,7&seasons=2024-2025,2025-2026&months=2026-01,2026-03`.

### 7.2 Application en base

Chaque `.Where()` scalaire devient conditionnel sur liste, sur le motif déjà
éprouvé :

```csharp
// avant
if (options.TeamId.HasValue)
    query = query.Where(e => e.TeamId == options.TeamId.Value);

// après
if (options.TeamIds.Count > 0)
    query = query.Where(e => options.TeamIds.Contains(e.TeamId ?? 0));
```

À appliquer dans les **trois** constructeurs — `BuildEventsQuery` (`:1058`,
syntaxe méthode), `BuildTimePlayersQuery` (`:1201`, syntaxe requête
`from … where …`), `BuildMatchesQuery` (`:1267`, dont un `EXISTS` corrélé) — puis
dans `AnalyticsExportService`, `PositionProfileService`, `CohortAnalyticsService`
et les **cinq `CloneOptions`**.

Note : la casse est déjà appliquée deux fois (`StatsScopeNormalizer.NormalizeText`
puis `MatchFilterNormalizer.Normalize`, implémentations identiques). On ne
normalise pas une troisième fois, et surtout **pas dans la clause SQL** : le
commentaire `AnalyticsInfrastructure.cs:1215-1216` documente que
`Trim().ToUpper()` en a été retiré délibérément pour rester sargable.

### 7.3 Le filtre Mois

Il n'y a **pas de colonne `Month`** en base. `matchs.Date` est `datetime(6)`
nullable, avec un index dédié. Le filtre mois est donc un filtre de plage de
dates.

L'écriture naïve `months.Contains(d.Year * 100 + d.Month)` produit
`YEAR(date)*100 + MONTH(date) IN (...)`, non sargable : l'index sur `Date`
devient inutilisable. Voie à deux vitesses :

1. Les mois sélectionnés sont regroupés en **plages contiguës** (janvier +
   février → une seule plage 01/01 → 28/02).
2. **Une seule plage** → `Date >= from && Date <= to`, sargable. Cas de loin le
   plus fréquent.
3. **Plusieurs plages disjointes** → `OR` de `BETWEEN` par plage, toujours
   sargable, par composition d'expressions, sans nouvelle dépendance.

Ce regroupement vit dans une fonction pure et testée à part,
`MonthRangeResolver` : c'est la seule logique non triviale côté API, elle doit
être testable seule. (Mon choix.)

**Matchs sans date — décision de Donovan.** Un match sans date appartient à une
saison mais à aucun mois. Dès qu'un mois est coché, ces matchs **sortent du
périmètre** (c'est la seule option honnête), **et la barre affiche le nombre de
matchs écartés** — par exemple « 3 matchs sans date écartés ». Sans cet
indicateur, « tous les mois de 2025-2026 » ne redonnerait pas le total de la
saison sans qu'on sache pourquoi : exactement l'anti-objectif « chiffres faux ».

### 7.4 Scope global partagé

`AnalysisScopeSnapshot` passe aux listes et gagne les deux dimensions qui lui
manquaient (`PositionIds`, `Months`) :

```csharp
public sealed record AnalysisScopeSnapshot(
    IReadOnlyList<int>    CompetitionIds,
    IReadOnlyList<string> CompetitionNames,
    IReadOnlyList<int>    TeamIds,
    IReadOnlyList<string> TeamNames,
    IReadOnlyList<int>    PositionIds,
    IReadOnlyList<string> Seasons,
    IReadOnlyList<string> Days,
    IReadOnlyList<string> Months)
```

C'est un changement de type sur un record partagé : les six pages qui le
publient et Export qui le lit cessent de compiler tant qu'ils ne sont pas migrés.
C'est la raison pour laquelle le chantier se fait d'un bloc et non page par page.

### 7.5 Catalogues d'options

`MatchFilterCatalog` et `SmartFilterCatalog` prennent des listes. Les signatures
mono-valeur sont conservées en surcharge là où elles sont appelées ailleurs.

```csharp
GetDays(matches, IReadOnlyList<string> seasons)
GetMonths(matches, IReadOnlyList<string> seasons)
ApplyScope(matches, IReadOnlyList<string> seasons,
                    IReadOnlyList<string> days,
                    IReadOnlyList<string> months)
```

`ApplySeasonAndDay` devient `ApplyScope` et prend aussi les mois : aujourd'hui
les listes de matchs de Matches et Teams ignorent le mois. (Incohérence existante
corrigée au passage — mon choix.)

**Cascade des options.** Les options proposées restent contraintes par les autres
sélections : les mois et journées offerts sont ceux des saisons sélectionnées.
Quand une sélection de saison invalide des mois déjà cochés, ces mois sont
**désélectionnés silencieusement** plutôt que conservés — sinon on obtient un
périmètre vide sans l'avoir demandé. (Mon choix.)

### 7.6 Cohorte de percentiles — le point délicat

Vérification faite : la cohorte de référence du radar de benchmark est bâtie sur
le poste **de la joueuse elle-même** (`CohortAnalyticsService.cs:109-110`, dérivé
de `playerAcc.PositionCode`), **pas** sur le filtre de poste. **La
multi-sélection de poste ne casse donc pas les percentiles** et ne demande aucun
changement de ce côté. C'est la bonne nouvelle du chantier.

Le danger est ailleurs, et il est réel :

- La cohorte est cadrée par `BuildScopeOptions(competitionId, season)`
  (`CohortAnalyticsService.cs:198-205`) — **compétition et saison scalaires
  uniquement**. Elle ignore déjà équipe, journée et mois.
- `PositionProfileService.cs:78-89` force `TeamId = null` dans les options de
  cohorte et ne porte qu'une saison ; `:103-107` teste l'égalité sur un
  `accumulator.TeamId` unique.

Si on élargit le périmètre de la joueuse sans élargir celui de la cohorte, on
compare un cumul deux saisons à une cohorte d'une saison. Le percentile aurait
l'air normal et serait faux — l'anti-objectif n°2.

**Décision — corrigée en cours de réalisation le 2026-12-05.** La première
version de ce document disait « la cohorte suit exactement le même périmètre que
la joueuse ». **C'était trop général et c'était faux pour la dimension équipe.**

Les dimensions ne jouent pas le même rôle :

| Dimension | La cohorte suit ? | Pourquoi |
|---|---|---|
| Saisons, journées, mois | **Oui** | Nécessité arithmétique. Comparer un cumul deux saisons à une distribution d'une saison ne veut rien dire. |
| Compétitions | **Oui** | Comparer entre compétitions de niveaux différents n'est pas une comparaison. |
| Équipes | **Non** | Un filtre équipe choisit *qui on regarde*, il ne redéfinit pas *à qui on la mesure*. |
| Poste | **Non** (déjà le cas) | Dérivé de la joueuse elle-même (`CohortAnalyticsService.cs:109-110`), pas du filtre. |

Restreindre la cohorte à une équipe laisserait une joueuse comparée aux une ou
deux coéquipières de son poste : ça détruit le percentile au lieu de le cadrer.
Élargir la population est tout l'intérêt d'un percentile ; c'est la fenêtre
temporelle qui doit coïncider.

Deux éléments du code existant confirmaient déjà cette intention, et la première
version de ce document les contredisait :
- `PositionProfileService` forçait `TeamId = null` pour la cohorte, avec le
  commentaire `// P1-2: … cohort is the superset; derive team-filtered view in memory`.
- Un test s'appelle `PositionProfileService_UsesAllTeamsForGoalkeeperCohort`.

`CohortQuery` passe donc aux listes et reçoit `Seasons`, `Days`, `Months`,
`CompetitionIds` — **pas** `TeamIds` pour son périmètre de requête. Toute vue
par équipe est dérivée en mémoire depuis ce sur-ensemble. Un test de cohérence
verrouille l'invariant sur les dimensions temporelles : pour tout périmètre, la
cohorte et la joueuse comparée sont calculées sur la même fenêtre de matchs.

Note de maintenance : il existe **trois implémentations parallèles de percentile**
qui doivent rester synchronisées — `PositionProfileService.ComputePercentile`
(`:388-407`), `CohortAnalyticsService.ComputePercentile` (`:141-158`), et
`PositionBenchmarkBuilder.ComputePercentile` **dans le client**. On n'unifie pas
dans ce chantier (hors périmètre), mais tout changement de périmètre doit les
traverser toutes les trois.

### 7.7 Interface : puces cliquables

Choix de Donovan : puces partout, pour les six dimensions. Le style existe déjà
(chips de poste sur Players).

Un composant unique, `MultiChipFilter`, remplace les `<select>` de la barre :

```
Saison
[ Toutes ][ 2025-2026 x ][ 2024-2025 x ][ 2023-2024 ]

Poste
[ Tous ][ GB ][ AILG x ][ ARG ][ DC x ][ ARD ][ AILD ][ PIV ]
```

- La puce **« Toutes »** est active quand rien n'est sélectionné et vide la
  dimension au clic. Aucune sélection = aucune contrainte, comportement actuel
  du `<select>` vide.
- Clic = bascule. Pas de Ctrl/Shift : l'app tourne aussi en tactile (MAUI).
- Accessibilité : chaque puce est un `<button role="checkbox" aria-checked>`
  dans un groupe `role="group"` étiqueté par la dimension, navigable au clavier.

**Débordement — mon choix, à corriger si ça ne convient pas.** C'est le risque
signalé au départ : quatorze équipes et dix mois en puces remplissent l'écran.
Plutôt que de changer de motif, la dimension longue est **repliée à deux lignes**
avec un bouton `+ 8 autres`, et les valeurs sélectionnées sont **remontées en
tête** pour rester visibles une fois replié. Les dimensions courtes (saison,
poste) ne sont jamais repliées. Un bouton « Tout effacer » donne une porte de
sortie.

### 7.8 Déclenchement du rechargement

Chaque bascule déclenche aujourd'hui un rechargement complet (jusqu'à dix appels
parallèles). Cocher quatre équipes une par une lancerait quatre vagues.

**Anti-rebond de 350 ms** sur la publication du scope, avec annulation de la
vague précédente (`CancellationToken`). L'alternative — un bouton « Appliquer » —
serait plus simple mais changerait le ressenti actuel, où le résultat suit
immédiatement le filtre. (Mon choix.)

### 7.9 Export

Export est pleinement dans le périmètre (décision de Donovan). Deux points
concrets :

- Les libellés et le nom de fichier sont bâtis sur un `opts.Season` scalaire
  (`AnalyticsExportService.cs:466`, `:1202-1203`) et
  `SeasonPlayerExportWriter.cs:189`, `:259`. Ils passent à une forme lisible pour
  plusieurs valeurs — `2024-2025+2025-2026`, et au-delà de trois valeurs un
  `3-saisons` plutôt qu'un nom de fichier interminable. (Mon choix.)
- La `CloneOptions` lessive de l'export (§5.5) est corrigée dans ce chantier :
  elle est sur le chemin modifié, et la laisser tronquerait le périmètre
  multiple.

### 7.10 Deep-link

Les paramètres d'URL suivent la même convention CSV, pour qu'un lien partagé
restitue la sélection complète.

---

## 8. Ordre de réalisation

**Étape 0 — préserver le travail en cours (décision de Donovan).** Commiter les
4 fichiers du prototype de filtre mois (`MatchFilterCatalog.cs`, `Players.razor`,
`Teams.razor`, `Matches.razor`) sur la branche courante, avec un message qui dit
ce que c'est. **Ne pas toucher** au chantier RecruitmentScoring
(`Services/Recruitment/`, `HandWStat.Tests/Unit/RecruitmentScoringTests.cs`,
`wwwroot/app.css`, les `.razor.css`). Commits par fichiers nommés, jamais
`git add -A`, `git status` avant chaque commit.

Puis, dicté par la chaîne de dépendances :

1. **Core** — les trois DTO de requête : ajout des champs pluriels.
2. **API** — `StatsScopeNormalizer` + `MonthRangeResolver` et leurs tests. Rien
   d'autre ne bouge : les tests existants restent verts, ce qui prouve que la
   fusion scalaire→liste est neutre **au niveau objet** (pas SQL, cf. §5.6).
3. **API** — les 3 constructeurs de requête, les 5 `CloneOptions`, puis les 31
   signatures via `BuildOptions`.
4. **API** — `CohortQuery` et les deux services de cohorte (§7.6), avec le test
   d'invariant cohorte/joueuse.
5. **API — validation réelle**, en lecture seule via SSH. C'est l'étape qui
   remplace le filet de sécurité manquant :
   - un cumul de deux saisons égale la somme des numérateurs des deux saisons
     prises séparément, et les taux sont recalculés, pas moyennés ;
   - `EXPLAIN` sur les requêtes mois à une et plusieurs plages, pour vérifier que
     l'index sur `Date` est bien utilisé ;
   - comptage des matchs sans date, qui alimente l'indicateur du §7.3.
6. **Client** — copie des DTO, `ApiQueryBuilder`, `AnalysisScopeSnapshot`, les
   deux catalogues de filtres.
7. **Client** — composant `MultiChipFilter`.
8. **Client** — bascule des six pages + Export.
9. **Vérification visuelle réelle** : chaque page ouverte dans l'app, erreurs
   console et échecs réseau relevés, responsive à ~375 px et en bureau,
   navigation clavier des puces.

Branches dédiées dans les trois dépôts. **L'API doit être déployée avant la
livraison du client** : un nouveau client qui enverrait `seasons=` à l'API
actuelle recevrait des chiffres non filtrés, silencieusement. Le déploiement
dépend du runbook en cours (§5.7) et **ne se fera pas sans accord explicite**.

---

## 9. Ce qui est laissé au réalisateur

- Le découpage exact des commits à l'intérieur de chaque étape.
- La structure interne du `MultiChipFilter` (paramètres génériques vs typés) et
  son emplacement dans `Components/Shared/`.
- Le nommage des nouveaux tests et leur répartition entre fichiers.
- La technique de composition d'expressions du `OR` de `BETWEEN` (§7.3), tant
  qu'elle n'introduit pas de dépendance et reste testée.
- Les seuils « dimension courte / longue » du repli (§7.7), à calibrer sur les
  données réelles.

---

## 10. Mes choix, à vérifier en relisant

1. Repli à deux lignes des dimensions longues, sélection remontée en tête (§7.7).
2. Anti-rebond 350 ms plutôt qu'un bouton « Appliquer » (§7.8).
3. Désélection silencieuse des valeurs devenues hors périmètre (§7.5).
4. `Months` et `From`/`To` s'intersectent quand les deux arrivent (§7.1).
5. Correction au passage du mois ignoré dans les listes de matchs (§7.5).
6. Cohorte de percentiles alignée sur le périmètre de la joueuse (§7.6) — forcé
   par la correction, pas une préférence.
7. Nom de fichier d'export : `A+B` jusqu'à trois valeurs, `N-saisons` au-delà
   (§7.9).
8. Correction de la `CloneOptions` lessive de l'export (§7.9).

---

## 11. Découvert en route, hors périmètre

Signalé sans être corrigé ici, pour décision séparée :

- **Sécurité — mot de passe MySQL en dur dans des fichiers suivis par git** :
  `apply-migration.sh:4` et `check-schema.sh:3` (utilisateur `HBuser`, base
  `hbdb`). Le secret est dans l'historique git : le supprimer ne suffit pas, il
  faut **faire tourner le mot de passe**.
- `MatchSummaryDto.Season` est **toujours null** sur
  `GET api/stats/matches/{id}/summary` : `AnalyticsService.GetMatchSummaryAsync`
  (`:108-124`) copie `Day` mais n'assigne jamais `Season`, alors que
  `LoadMatchAsync` (`:597`) le sélectionne.
- `PlayerGlobalStatsDto.SeasonsPlayed` est alimenté par une requête **sans aucun
  filtre de périmètre** (`PlayerStatsService.cs:89-100`).
- `AnalyticsExportService.BuildQueryOptions` (`:269-287`) ne renseigne `PlayerId`
  que si `PlayerIds.Count == 1` et ne remplit jamais `opts.PlayerIds` : le
  périmètre multi-joueuses de l'export est perdu.
- `LeagueAnalyticsService.cs:94-95` renvoie une équipe unique issue de la
  première ligne rencontrée : une joueuse ayant changé de club se voit attribuer
  une équipe arbitraire, là où `ApplyTo` (`:902-935`) sait résoudre l'équipe
  dominante.
- `HandballManagerAPI.sln` ne restaure pas (MSB3202, chemin cassé vers Core).
  Seuls les builds par csproj fonctionnent.

### Constats de la revue finale, laissés ouverts (2026-12-06)

Consignés ici parce qu'un commentaire de code renvoyant à un fichier ignoré par
git n'est pas un enregistrement durable.

- **Le sélecteur de matchs de l'export est tronqué.** `Export.razor` demande
  `pageSize: 300` sur 2 469 matchs, et `MatchesController` trie par
  `OrderByDescending(Date)` **avant** `Skip`/`Take` : le sélecteur ne détient donc
  que les 300 matchs les plus récents du périmètre **élargi**. Avec deux équipes
  d'une saison antérieure, il peut n'en proposer aucun, sans rien afficher qui
  l'explique. Même classe de défaut que la troncature corrigée côté annuaire des
  joueuses, mais **préexistante** à ce chantier. Correctif disponible sans toucher
  `MatchesApiClient` : passer par `GetAllMatchesAsync`, qui pagine déjà jusqu'à
  épuisement, puis narrower avec `MatchFilterCatalog.FilterByTeams` /
  `FilterByCompetitions` comme le font déjà Players, Matches, Teams et Home.
  Environ cinq lignes.
- **L'annuaire des joueuses coupe toujours à 500 lignes.** Le serveur borne
  `pageSize` par `Math.Clamp(pageSize, 1, 500)`. Le filtrage se fait désormais
  côté serveur **avant** la pagination, donc les bonnes joueuses sont renvoyées —
  mais un périmètre large en dépasse 500 sans pagination ni mention à l'écran.
  Un périmètre d'une seule équipe en compte 159 (cf. §12.1), donc le dépassement
  est atteignable.
- **`ScopeScalarShorthand.MonthWindow` reste inexacte d'un instant, délibérément.**
  Les deux correctifs évidents sont pires : `api/Players/{id}/matches` et
  `api/Matches` ne lisent pas `months`, donc supprimer `From`/`To` élargirait en
  silence une liste de matchs filtrée par mois ; et `AddTicks(-1)` entre en
  collision avec la troncature serveur `to.Value.Date` (six sites vérifiés), ce
  qui exclurait **tout** match d'un soir du dernier jour du mois. La borne
  actuelle sur-inclut seulement un match daté exactement 00:00:00 du 1er. Ne pas
  resserrer sans d'abord retirer la troncature côté serveur.
- **`MonthWindow` renvoie `(null, null)` au-delà d'un mois**, donc une sélection
  de deux mois atteint ces deux endpoints sans aucune contrainte de mois. Des mois
  contigus pourraient s'exprimer en une fenêtre exacte — `MonthRangeResolver` fait
  déjà cette fusion côté serveur.
- **Trois rubans de périmètre n'affichent pas la dimension Mois** alors que la
  page l'applique : `Compare.razor:732-740`, `Matches.razor:1137-1144` et
  `Players.razor:1381-1389` (Players compense par `MonthScopeLabel`).
- **Aucune vérification au navigateur** n'a pu être faite : les serveurs MCP
  Playwright et Chrome DevTools ne se connectent pas, la cible est MAUI, et cinq
  des sept barres de filtres enferment leur contenu dans un tiroir piloté par un
  drapeau privé sans paramètre d'URL pour l'ouvrir. Restent donc non vérifiés : le
  rendu à ~375 px, l'ordre de tabulation, le contraste, et le clic réel à travers
  le circuit Blazor. Le comportement de clic du composant est couvert par
  7 tests bUnit.

---

## 12. Validation réelle

Mesures faites sur la base de production, API déployée en `08453f4`. Elles sont la
justification de trois décisions de code non évidentes ; sans elles, les
commentaires correspondants ressemblent à des précautions arbitraires.

### 12.1 Cumul exact — plusieurs valeurs font bien un seul périmètre

| Requête | Joueuses |
|---|---|
| `teamId=2` | 159 |
| `teamIds=2` | 159 |
| `teamIds=2,7` | 320 |
| `season=2024-2025` | 268 |
| `seasons=2024-2025` | 268 |
| `seasons=2024-2025,2023-2024` | 353 |

Scalaire et pluriel à une valeur donnent le même compte : la fusion
`StatsScopeNormalizer` n'ajoute pas de contrainte. Deux valeurs donnent l'union,
pas une intersection ni un résultat vide.

Sur les chiffres : joueuse 82, deux saisons cumulées, **84 + 71 = 155** buts, temps
de jeu exact à la seconde. Le taux est un **ratio de sommes** (39,5408 %) et non une
**moyenne de taux** (39,6406 %) — c'est le bon choix, mais l'écart est mesurable et
visible à l'écran, donc attendu plutôt que suspect.

### 12.2 Casse et accents — pourquoi aucune normalisation n'est ajoutée

La collation de `matchs.Season` et `matchs.Day` est `utf8mb4_0900_ai_ci` :
insensible à la casse **et** aux accents. **Zéro** ligne de casse mixte sur les deux
colonnes. Le `ToUpperInvariant()` appliqué côté serveur aux listes plurielles n'est
donc pas une correction mais une mise en cohérence avec le chemin scalaire
(`MatchFilterNormalizer.Normalize`) : les deux normalisent de la même façon, donc le
`Contains` de l'union reste consistant quelle que soit la provenance de la valeur.

### 12.3 Dates incohérentes — pourquoi l'indicateur de date implausible existe

**Zéro** match avec `Date` NULL. Mais **705 matchs sur 2 469 (28,6 %)** portent une
date dont l'année tombe hors des années nommées par leur propre saison, dont **671
partagent trois horodatages de remplissage**.

Conséquence directe, mesurée : filtrer `2026-08` renvoie **697 matchs dont 6**
appartiennent réellement à ce mois. Le filtre Mois est fidèle à la donnée ; c'est la
donnée qui est fausse. D'où la note `DescribeImplausibleDates`, affichée sur Players,
Teams et désormais Matches : elle explique au lecteur pourquoi un total peut dépasser
ce que les libellés de saison laissaient prévoir.

### 12.4 Plans d'exécution — ce que coûte le filtre mois

- Un filtre mois **à trois intervalles** produit un vrai *multi-interval range scan*
  sur `IX_matchs_Date` : les trois plages sont balayées séparément, pas fusionnées en
  une plage englobante.
- Un intervalle unique est sargable.
- La table dérivée de `BuildTimePlayersQuery` est **fusionnée, pas matérialisée**, donc
  le prédicat mois reste appliqué sur `matchs.Date`, là où vit l'index.
- `COALESCE(col, 0) IN (…)` fait passer `possible_keys` de trois index composites à
  **aucun**. C'est la raison d'être de `ToNullableIds` : comparer des `int?` à une
  liste de `int?` conserve l'index, enrober la colonne dans `COALESCE` le détruit.

### 12.5 Le correctif de filtre équipe — et ce qu'il ne corrige pas

Le correctif récupère **6 584 lignes `TimePlayers` sur 9 966 (66 %)** dont le
`TeamLabel` ne correspond à aucun `Team.Name`.

Reste un défaut **préexistant et hors périmètre** : **2 364 lignes (24 %)**
attribuent du temps de jeu à un club qui n'a pas joué ce match, parce que le repli
utilise le club **actuel** de la joueuse. Le corriger demande une table d'alias
`TeamLabel` → `Team.Id`, à traiter séparément.
