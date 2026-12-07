# Hall of Legends — refonte UI/UX + stats manquantes

**Date :** 2026-12-05
**Statut :** en attente de validation
**Périmètre :** `Components/Pages/Legends.razor{,.cs,.css}`, `Models/Contracts/ApiContracts.cs`,
HandballManagerCore `DTO/AnalyticsDtos.cs`, HandballManagerAPI `Analytics/PlayerStatsService.cs`

---

## 1. Intention et pourquoi

Le Hall of Legends est la page vitrine du produit : elle présente les records all-time du club.
Dans son état actuel elle remplit sa fonction mais rate son objectif d'impact. Quatre reproches
précis, formulés par le propriétaire du produit :

1. **Trop terne visuellement** — tout est en texte et en aplats, aucune photo dans les classements,
   peu de relief, peu de couleur en dehors de l'accent `--signal-500`.
2. **Trop statique** — hors les `:hover`, rien ne vit. Aucune hiérarchie visuelle qui donne du
   mouvement ou de l'échelle entre la 1re et la 20e.
3. **Il manque des infos clés en un coup d'œil** — il faut cliquer sur chaque onglet pour savoir
   qui domine une catégorie, et les lignes de classement n'exposent qu'une seule métrique.
4. **Les onglets ne sont pas assez expressifs** — quatre boutons texte identiques, aucun aperçu
   de leur contenu.

En parallèle, cinq statistiques de handball que le staff utilise réellement sont absentes de la
page alors que l'API les calcule déjà : **contres**, **PF provoqués**, **buts sur 7m**,
**7m obtenus**, et **arrêts sur 7m** pour les gardiennes.

L'enjeu est donc double et indissociable : la page doit devenir plus dense en information *et*
plus lisible. Ajouter cinq stats à une mise en page déjà terne l'aurait rendue illisible ; refaire
le visuel sans ajouter les stats aurait laissé la page incomplète pour le staff.

---

## 2. Objectifs

- Les cinq statistiques demandées sont visibles sur la page, à l'endroit où elles ont du sens.
- On sait qui domine chacune des quatre catégories **sans cliquer**.
- Chaque ligne de classement porte sa métrique principale *et* 2 à 3 métriques de contexte.
- Les classements donnent une sensation d'échelle : voir d'un coup que la 1re est très au-dessus
  de la 10e, ou au contraire que c'est serré.
- Les joueuses sont identifiables visuellement (photo / initiales) dans les classements.
- Les onglets donnent un aperçu de leur contenu.

## 3. Non-objectifs

- **Pas de restructuration des cinq sections.** Hero · The Legend · Podium · Wall · Record Book
  restent dans cet ordre, avec ce rôle. (C'est l'arbitrage de l'approche retenue, cf. §5.)
- **Pas de nouvel endpoint.** On enrichit le DTO de `api/Stats/legends`, on n'en crée pas d'autre.
- **Pas de filtres** (saison, équipe, compétition) sur le Hall of Legends : la page reste
  « toutes saisons confondues », c'est son identité.
- **Pas de changement sur les autres pages**, même si elles consomment `PlayerGlobalStatsDto`.
- Pas de page de détail joueuse depuis le Hall (les cartes restent non cliquables, `cursor: default`).

## 4. Anti-objectifs

Ce qui ferait de ce travail un échec même s'il « marche » :

- **Casser la discipline des design tokens.** Les tokens `--paper-*` (champagne) sont réservés
  exclusivement à la #1 / The Legend. Si l'enrichissement visuel dilue ce code couleur, la
  hiérarchie de la page s'effondre.
- **Régresser le responsive ou l'accessibilité.** Les breakpoints existants (900 / 768 / 480 /
  380 px), `prefers-reduced-motion`, et la sémantique `role="tablist"` / `role="tab"` /
  `aria-selected` / `role="list"` doivent survivre. Une tab-bar transformée en cartes doit rester
  un vrai tablist navigable au clavier.
- **Changer silencieusement le classement d'une catégorie existante.** Si « Défenseuses » passait
  d'un tri par interceptions à un tri par impact défensif composite, les classements affichés
  changeraient sans que personne ne l'ait demandé. Interdit sans décision explicite. (Une seule
  exception, décidée explicitement : la sélection de The Legend, cf. §7.3.)
- **Afficher un pourcentage trompeur.** Une joueuse à 1 tir et 1 but ne doit pas apparaître à
  « 100 % de réussite » dans un classement. La page doit respecter la politique de qualité
  existante (§7.10).
- **Rendre la page dépendante d'un déploiement API simultané.** Le client doit rester lisible et
  correct si l'API déployée est antérieure (champs absents → 0).
- **Alourdir la page.** Les recalculs LINQ se font déjà sur l'ensemble des joueuses à chaque
  changement d'onglet ; n'empirons pas.

---

## 5. Approches considérées

### Approche A — Enrichi : facelift + nouvelles stats *(retenue)*

Les cinq sections sont conservées et retravaillées une par une. Les onglets deviennent des cartes
avec aperçu du champion. Les lignes du Wall gagnent un avatar et une bande de stats de contexte.
Les nouvelles stats s'intègrent dans les contextes existants et ajoutent des entrées au Record Book.

- **Pour :** répond aux quatre reproches point par point, risque de régression faible, pas de
  refactoring structurel des composants Blazor.
- **Contre :** reste dans le cadre visuel actuel ; pas de rupture esthétique spectaculaire.

### Approche B — Panneaux fusionnés : refonte structurelle modérée

Suppression du Record Book en tant que section. Chaque onglet devient un panneau autonome :
champion de la catégorie en grand format, puis classement, puis les records de la catégorie.

- **Pour :** plus d'information par catégorie sans scroller ; visuellement plus ambitieux.
- **Contre :** réorganise le flux de lecture de la page, davantage de refactoring Blazor, et les
  gains utilisateur au-delà de l'approche A restent marginaux — on restructure surtout pour
  restructurer.

### Décision

**Approche A**, validée en conversation. Elle adresse les quatre reproches de façon traçable
(terne → avatars et accents ; statique → jauges et entrée échelonnée ; infos manquantes → bandes
de contexte ; onglets inexpressifs → cartes avec aperçu) pour un risque de régression nettement
plus faible que B.

---

## 6. Contraintes techniques

Relevées en lisant le code, elles conditionnent le découpage du travail.

### 6.1 HandWStat est une application MAUI Blazor Hybrid

`HandWStat.csproj` cible `net10.0-android;net10.0-ios;net10.0-maccatalyst` (+ `net10.0-windows`
sous Windows). Ce n'est **pas** une application web Blazor Server.

Conséquence directe : **la validation visuelle par navigateur n'est pas possible**. Il n'y a pas de
serveur de dev à ouvrir, le rendu se fait dans un `BlazorWebView`. Le serveur MCP Playwright est
par ailleurs indisponible sur cette session. Le rendu devra être validé par le propriétaire du
produit en lançant l'application ; le travail livré ne pourra pas s'appuyer sur une capture d'écran
automatisée. Cette limite doit être annoncée explicitement, pas contournée par une supposition.

### 6.2 Le DTO existe en deux copies indépendantes

| Copie | Chemin | Rôle |
|---|---|---|
| Source API | `HandballManagerCore/.../DTO/AnalyticsDtos.cs` (net8.0) | sérialisée par l'API |
| Copie client | `handwstzat/Models/Contracts/ApiContracts.cs` | cible de désérialisation |

`HandWStat.csproj` n'a **aucune `ProjectReference`** vers HandballManagerCore : le client est
découplé et ne communique qu'en JSON. Les deux copies ont déjà divergé (`GoalSharePct` et
`DirectInvolvementPct` existent côté Core, pas côté client) — c'est un fonctionnement assumé :
le client ne déclare que les champs qu'il utilise.

Conséquence : ajouter un champ demande une modification **dans les deux fichiers**, plus
l'affectation dans `PlayerStatsService.ToGlobalDto`.

### 6.3 L'API est un déployable séparé

Les nouveaux champs n'apparaîtront dans les réponses qu'après un redéploiement de l'API. Le client
doit donc traiter l'absence comme un zéro et masquer les métriques à zéro plutôt que d'afficher
« 0 contre » partout en attendant le déploiement.

**Répartition décidée :** les modifications des trois dépôts (handwstzat, HandballManagerCore,
HandballManagerAPI) font partie de cette livraison, sur des branches dédiées, compilées et testées
des deux côtés. **Le déploiement de l'API reste à la charge du propriétaire du produit.**

Conséquence sur la recette : entre la livraison du code et le déploiement de l'API, la page
s'affichera dans son état actuel enrichi du seul visuel, sans les cinq statistiques. Ce n'est pas
un défaut mais le comportement attendu de §7.9 — à garder en tête pour ne pas conclure trop vite
à un travail incomplet lors de la validation visuelle.

### 6.4 Couverture photo partielle sur les joueuses historiques

`PlayerPhotoAssetResolver.Resolve` cherche dans l'ordre : le champ `Photo` du DTO, puis
`PlayerPhotoCatalog` par `playerId`, puis par couple (nom, équipe). La couverture des joueuses
historiques est **partielle** : une partie seulement du Hall aura une photo.

Conséquence : le repli en initiales n'est pas un cas marginal, c'est un état courant de l'interface.
Il doit donc être **soigné au même niveau que la photo** (monogramme lisible, fond qui s'intègre à
la carte, pas d'effet « case vide »), sinon l'ajout d'avatars dégrade la page au lieu de
l'enrichir — exactement le reproche qu'on cherche à corriger.

### 6.5 Tests : xUnit sans bUnit

`HandWStat.Tests.csproj` référence xunit 2.9.3, `Microsoft.NET.Test.Sdk`, `coverlet.collector` —
**pas de bUnit**. Les tests de composants existants (`DashboardPlayerTableTests`,
`ComparePage_ChartKeyTests`, `MetricComponentTests`) testent de la logique extraite dans des
classes, pas du rendu.

Conséquence : la logique de classement et de définition de colonnes doit être extraite de
`LegendsBase` dans une classe pure et testable. Il n'existe aujourd'hui aucun test sur Legends.

---

## 7. Le « comment » décidé

### 7.1 Mapping des statistiques — vérifié dans le code

Chaque stat demandée a été tracée jusqu'au nom d'événement source dans
`AnalyticsInfrastructure.cs`, ce qui lève toute ambiguïté de nommage :

| Stat demandée | Événement source | Champ accumulateur | État du DTO |
|---|---|---|---|
| Contres | `"Contre Reussi"` | `CounterSuccesses` | **à ajouter** |
| PF provoqués | `"Provoque Passage force"` | `ForcedPassages` | **à ajouter** |
| 7m obtenus | `"Penalty obtenu"` | `PenaltiesWon` | **à ajouter** |
| Arrêts sur 7m | `"Gardien arrete le penalty"` | `GoalkeeperPenaltySaves` | **à ajouter** |
| Buts sur 7m | — | `PenaltyGoals` | **déjà présent** (`PenaltyGoalCount`) |

Deux pièges de nommage écartés au passage, à ne pas re-confondre lors de l'implémentation :

- **`ForcedPassages` ≠ `PassageEnForce`.** `ForcedPassages` vient de « Provoque Passage force » et
  compte dans `DefensiveImpact` (le passage en force que la joueuse a *provoqué*, action
  défensive positive). `PassageEnForce` vient de « Passage en force » et compte dans
  `TotalTurnovers` (le passage en force qu'elle a *commis*, perte de balle). « PF provoqué » est
  bien `ForcedPassages`.
- **`CounterSuccesses` ≠ contre-attaque.** L'événement est « Contre Reussi » : c'est le contre
  défensif (tir contré), pas la contre-attaque. À ne pas confondre non plus avec `TirContre`,
  qui est le même fait vu depuis la tireuse.

Les quatre nouveaux champs sont nommés dans le style du DTO existant :
`CounterCount`, `ForcedPassageCount`, `PenaltiesWonCount`, `PenaltySaveCount`.

### 7.2 Section 1 — Hero

Les trois compteurs (athlètes / buts / matchs) restent. Pas de changement structurel : c'est la
section qui fonctionne le mieux. Seul ajout envisagé, laissé au constructeur : un quatrième
compteur si l'équilibre visuel de la ligne le supporte sur mobile.

### 7.3 Section 2 — The Legend (#1), désormais ouverte aux gardiennes

**Décision produit explicite, validée en conversation.** Aujourd'hui `TopLegend` est calculé en
`Players.Where(p => !p.IsGoalkeeper).OrderByDescending(p => p.TotalGoals).FirstOrDefault()`
(`Legends.razor.cs:54-57`) : une gardienne ne peut structurellement jamais occuper la carte
vedette. Le branchement gardienne déjà présent dans le template (`Legends.razor:71-72`) est donc
du code mort. Le slot s'ouvre à toutes les positions.

Cela demande de définir sur quelle base comparer une gardienne et une buteuse, puisque buts et
arrêts ne sont pas commensurables.

#### Règle retenue : la dominance dans sa propre catégorie

The Legend est **la joueuse qui domine le plus sa catégorie**, et non celle qui affiche le plus
gros nombre brut. Pour chacune des quatre catégories (buteuses, passeuses, défenseuses,
gardiennes), on calcule l'écart relatif entre la leader et la **médiane des joueuses qualifiées**
de cette catégorie. La leader dont l'écart relatif est le plus grand devient The Legend.

```
dominance(catégorie) = valeur de la leader / médiane des valeurs de la catégorie
The Legend = la leader dont dominance(.) est maximale
```

Pourquoi cette règle plutôt qu'une autre :

- **Elle est sans unité**, donc elle compare légitimement des arrêts à des buts.
- **Elle ne favorise pas mécaniquement les gardiennes.** Un cumul brut du type
  « buts + passes + arrêts » les mettrait presque toujours devant, les arrêts étant des
  événements beaucoup plus fréquents que les buts. Un ratio à la médiane de la catégorie neutralise
  cet effet d'échelle.
- **Elle est explicable en une phrase**, ce qui compte pour une carte vedette : « la joueuse qui
  écrase le plus sa catégorie ».
- **Elle donne enfin un contenu à la carte.** L'écart devient l'information principale affichée,
  ce qui répond directement au reproche « il manque des infos clés » sur la section la plus visible
  de la page.

La médiane est préférée au dauphin (#2) pour la stabilité : un ratio à la #2 vaut ~1,0 partout dès
que le haut de tableau est serré, et le gagnant devient alors quasi arbitraire.

Garde-fous nécessaires :

- Les catégories dont l'effectif qualifié est trop faible sont écartées du calcul, via la politique
  de qualité existante (§7.10). Sans ce garde-fou, une catégorie à deux joueuses produirait un
  ratio énorme et remporterait le slot à tort.
- Médiane nulle ou catégorie vide ⇒ catégorie ignorée, pas de division par zéro.
- Si aucune catégorie n'est qualifiée, on retombe sur le comportement actuel (meilleure buteuse),
  ce qui garantit que la carte ne disparaît jamais.

#### Contenu de la carte

La bande de contexte passe de 3 à 5 éléments maximum, ceux à zéro étant masqués :

| | Bande de contexte |
|---|---|
| Joueuse de champ | matchs · saisons · passes décisives · buts 7m · 7m obtenus |
| Gardienne | matchs · saisons · % d'arrêts · arrêts 7m |

Le branchement gardienne du template, aujourd'hui mort, devient donc réellement atteignable —
y compris la métrique principale (`SaveCount` et l'unité « arr. »).

S'y ajoute la mention de dominance, qui est la nouveauté de la carte : par exemple
« 143 buts — 2,4× la médiane des buteuses ». La formulation exacte est laissée au constructeur.

Le code couleur champagne (`--paper-*`) reste strictement cantonné à cette section.

### 7.4 Section 3 — Podium

Inchangé dans sa structure (#2 à gauche, #1 au centre plus haut, #3 à droite). La carte de chaque
joueuse gagne sa photo en petit format au-dessus du médaillon, ce qui règle une partie du
reproche « terne » sur la partie haute de la page.

### 7.5 Section 4 — Onglets devenus cartes

Les quatre boutons texte deviennent quatre cartes, chacune affichant le nom de la catégorie, la
joueuse n°1 de cette catégorie et son chiffre-clé. L'onglet actif est marqué par l'accent
`--signal-500` et un fond plus soutenu.

```
Avant :  [ Buteuses ] [ Passeuses ] [ Défenseuses ] [ Gardiennes ]

Après :
 ┌────────────────────┐ ┌────────────────────┐ ┌────────────────────┐ ┌────────────────────┐
 │ BUTEUSES         ● │ │ PASSEUSES          │ │ DÉFENSEUSES        │ │ GARDIENNES         │
 │ M. Dupont          │ │ L. Martin          │ │ S. Bernard         │ │ A. Petit           │
 │ 143 buts           │ │ 87 passes          │ │ 54 interceptions   │ │ 312 arrêts         │
 └────────────────────┘ └────────────────────┘ └────────────────────┘ └────────────────────┘
   ▲ active
```

**Accessibilité — le motif ARIA est complété, pas seulement préservé.** L'implémentation actuelle
est un motif « onglets » incomplet : quatre `<button role="tab">` dans un `role="tablist"`, sans
`aria-controls`, sans `role="tabpanel"` sur le Wall, et sans gestion des flèches clavier
(`Legends.razor:167-184`). Puisque la tab-bar est de toute façon reconstruite, le motif est
complété : `aria-controls` sur chaque onglet, `role="tabpanel"` + `aria-labelledby` sur le Wall,
et navigation aux flèches avec `tabindex` glissant (l'onglet actif à `0`, les autres à `-1`).
C'est la règle d'accessibilité du projet (`CLAUDE.md` §5 : navigation au clavier, attributs ARIA)
qui l'impose, et le surcoût est faible maintenant que la logique passe dans une classe dédiée.

Le `:focus-visible` doit rester visible sur la carte entière. Sur mobile, les cartes restent dans
un conteneur à défilement horizontal comme aujourd'hui.

**Catégorie sans championne** (aucune gardienne dans les données, ou leader à zéro) : la carte
reste présente et activable — la retirer casserait le tablist — mais les deux lignes d'aperçu sont
remplacées par un unique tiret cadratin. Le nom accessible de l'onglet reste celui de la catégorie,
sans mention de championne.

### 7.6 Section 4 — Lignes du Wall enrichies

Trois ajouts par ligne :

1. **Avatar** (photo via `PlayerPhotoAssetResolver.Resolve`, initiales en repli) — cohérent avec
   ce que fait déjà `player-row` ailleurs dans l'application.
2. **Bande de contexte secondaire** : 2 à 3 métriques sous l'identité, dépendantes de l'onglet,
   les valeurs à zéro étant masquées.
3. **Jauge proportionnelle** : un remplissage horizontal discret en fond de carte, proportionnel à
   `valeur / valeur du n°1`. C'est la réponse principale au reproche « trop statique » : elle rend
   l'échelle du classement lisible instantanément, sans ajouter un seul chiffre à lire.

```
Avant :  #1  Marie Dupont · PIV · Équipe A · 4 sais.          143  buts    38 matchs · 56 passes

Après :  #1  [photo]  Marie Dupont · PIV · Équipe A · 4 sais.  143  buts    38 matchs · 56 passes
              ↳ 37 buts 7m · 12 7m obtenus · 68 % réussite
         ████████████████████████████████████████████████████  (jauge : 100 % du n°1)

         #7  [photo]  Claire Simon · ALG · Équipe B · 2 sais.    61  buts    24 matchs · 9 passes
              ↳ 4 buts 7m · 6 7m obtenus · 54 % réussite
         ██████████████████████                                (jauge : 43 % du n°1)
```

Métriques de contexte par onglet :

| Onglet | Métrique principale (inchangée) | Bande de contexte |
|---|---|---|
| Buteuses | `TotalGoals` | buts 7m · 7m obtenus · % réussite tir |
| Passeuses | `AssistCount` | buts · 7m obtenus |
| Défenseuses | `InterceptionCount` | contres · PF provoqués |
| Gardiennes | `SaveCount` | % d'arrêts · arrêts 7m |

**Décision explicite — les métriques de tri ne changent pas.** « Défenseuses » reste classé par
interceptions, et non par un impact défensif composite incluant les contres et les PF provoqués.
Modifier le tri changerait l'ordre des classements affichés aujourd'hui sans que ça ait été
demandé ; les deux nouvelles stats défensives sont donc exposées en contexte. Si un classement par
impact défensif composite est souhaité, c'est une demande distincte (elle supposerait aussi
d'exposer `DefensiveImpact` dans le DTO).

### 7.7 Section 5 — Record Book

Trois entrées ajoutées aux six existantes, chacune masquée si son record vaut zéro :

- **Record de contres** — `CounterCount`, **hors gardiennes** : c'est une action défensive de
  joueuse de champ, et cela aligne cette carte sur la « Défenseuse record » existante, qui exclut
  déjà les gardiennes.
- **Record de 7m obtenus** — `PenaltiesWonCount`, **toutes positions** : obtenir un 7m n'est pas
  propre à un poste, et cela aligne cette carte sur la « Passeuse record » existante, qui n'exclut
  pas les gardiennes.
- **Record d'arrêts sur 7m** — `PenaltySaveCount`, **gardiennes uniquement**.

Le périmètre de chaque nouvelle carte suit donc la convention de la carte existante la plus proche.
À noter que cette convention est aujourd'hui incohérente dans le code (buteuse et défenseuse
excluent les gardiennes, passeuse / matchs / saisons non — `Legends.razor:228-233`) ; on s'y
conforme sans la corriger, l'harmoniser modifierait des records affichés aujourd'hui et sort du
périmètre demandé.

La grille est déjà en `auto-fill minmax(15rem, 1fr)` : elle absorbe neuf cartes sans modification.

Le calcul des records se fait aujourd'hui en LINQ inline dans le template `.razor` (lignes 228-233).
Ce calcul passe dans la classe de logique extraite, à la fois pour être testable et pour éviter
neuf parcours de la liste à chaque rendu.

### 7.8 Mouvement

- Entrée échelonnée des lignes du Wall au changement d'onglet (décalage de quelques dizaines de
  millisecondes par ligne, plafonné pour que la 20e n'attende pas).
- Animation du remplissage des jauges à l'apparition.
- Les `:hover` existants sont conservés.
- Tout ce mouvement est neutralisé sous `prefers-reduced-motion: reduce`, en étendant le bloc déjà
  présent en fin de feuille de style.

### 7.9 Dégradation si l'API est antérieure

Les quatre nouveaux champs vaudront 0. Règle unique et uniforme : **toute métrique à zéro est
masquée** dans les bandes de contexte et la bande de The Legend, et toute carte de record à zéro
est masquée. La page se dégrade donc exactement vers son état actuel, sans zéros parasites. Cette
règle sert aussi en régime normal : une joueuse de champ n'a aucun arrêt sur 7m à montrer.

### 7.10 Pourcentages : réutilisation de la politique de qualité existante

La règle « masquer les zéros » suffit pour les compteurs (buts, contres, arrêts…) mais **pas pour
les taux**. Une joueuse à 1 tir et 1 but n'a pas un zéro à masquer : elle a « 100 % de réussite »,
affiché au milieu d'un classement, ce qui est trompeur.

Le projet a déjà une source de vérité pour ce problème : `Services/Analytics/AnalyticsQualityPolicy.cs`.
Vérifié dans le code, elle expose exactement ce qu'il faut :

- `EvaluateTier(...)` → `QualityTier` (`High` / `Medium` / `Low` / `NotApplicable`), avec
  `NotApplicable` dès que le dénominateur est nul ;
- `ShouldShow(result, AnalyticsDisplayContext.Rankings)` qui, en contexte classement, **exclut le
  palier `Low`** précisément pour éviter les positions trompeuses ;
- `ShouldExcludeFromRanking(...)` et `ReasonToUserMessage(...)` pour le reste.

Les deux taux affichés par la page (`ShotSuccessRate` sur l'onglet Buteuses, `GoalkeeperSaveRate`
sur l'onglet Gardiennes et dans le Record Book) passent donc par cette politique en contexte
`Rankings`, et s'affichent « — » quand elle ne les retient pas. C'est une classe statique, sans
injection de dépendances : le coût d'intégration est faible et la règle §3 du `CLAUDE.md`
(réutiliser avant de créer) impose de s'en servir plutôt que d'improviser un seuil local.

Le même garde-fou sert au calcul de dominance de The Legend (§7.3) pour écarter les catégories à
effectif insuffisant.

---

## 8. Découpage du travail

L'ordre est contraint : le client ne peut pas afficher ce que l'API n'envoie pas.

1. **API — HandballManagerCore** : ajouter les 4 propriétés à `PlayerGlobalStatsDto`
   (`AnalyticsDtos.cs`).
2. **API — HandballManagerAPI** : les affecter dans `PlayerStatsService.ToGlobalDto` depuis
   l'accumulateur. Compiler, exécuter les tests de l'API.
3. **Client — contrat** : ajouter les 4 propriétés à la copie de `Models/Contracts/ApiContracts.cs`.
4. **Client — logique** : extraire de `LegendsBase` une classe pure portant les classements, les
   définitions de colonnes par onglet, les valeurs maximales pour les jauges, le calcul des records
   et la sélection de The Legend par dominance. Tests xUnit sur cette classe.
5. **Client — template** : `Legends.razor` — cartes d'onglets (motif ARIA complet), avatars,
   bandes de contexte, jauges, nouvelles cartes de record, mention de dominance.
6. **Client — styles** : `Legends.razor.css` — cartes d'onglets, jauges, repli en initiales soigné,
   nouvelle grille de ligne, reprise des quatre breakpoints, extension du bloc
   `prefers-reduced-motion`.
7. **Vérification** : compilation, tests, puis relecture du responsive et de l'accessibilité.

Le point 4 avant le point 5 est volontaire : la logique est testable, le template non.

Les points 1 à 3 sont livrés sur des branches dédiées dans les trois dépôts ; le déploiement de
l'API reste à la charge du propriétaire du produit (§6.3).

**Coordination :** une autre session travaille en parallèle sur un chantier « filtres
multi-sélection » qui touche aussi `handwstzat/Models/Contracts/ApiContracts.cs` (point 3). Le
recouvrement a été signalé : les modifications portent sur des classes différentes du même fichier
(`PlayerGlobalStatsDto` ici, les DTO de requête là-bas), donc fusionnables sans heurt. À
re-vérifier au moment du merge.

## 9. Vérification

- `dotnet build` sur les projets touchés, des deux côtés, en signalant tout nouvel avertissement.
- `dotnet test` sur `HandWStat.Tests` et sur les tests de l'API.
- Tests nouveaux sur la classe de logique extraite :
  - classements par onglet (métriques de tri inchangées — test de non-régression) ;
  - valeur maximale pour les jauges, dont liste vide et maximum nul, sans division par zéro ;
  - sélection de The Legend par dominance : une gardienne peut gagner ; une catégorie à effectif
    insuffisant est écartée ; médiane nulle ignorée ; repli sur la meilleure buteuse quand aucune
    catégorie n'est qualifiée ;
  - sélection des records, avec le périmètre gardiennes de chaque carte (§7.7) ;
  - masquage des métriques à zéro, et « — » sur les taux non retenus par la politique de qualité.
- **Le rendu visuel ne pourra pas être vérifié automatiquement** (§6.1). La relecture du responsive
  et de l'accessibilité se fera par lecture du CSS et du balisage ; la validation visuelle finale
  revient au propriétaire du produit, dans l'application. Ce point sera annoncé comme non vérifié
  plutôt que supposé correct.

## 10. Laissé au constructeur

- Les valeurs exactes des tailles, espacements et durées, dans le respect des tokens existants.
- La mécanique CSS de la jauge (dégradé de fond, pseudo-élément ou élément dédié).
- L'organisation interne de la classe de logique extraite et son nom.
- La mise en page précise des cartes d'onglets sous 480 px.
- L'opportunité d'un quatrième compteur dans le Hero (§7.2).
- Le nombre exact de métriques de contexte affichées par ligne selon la largeur disponible.
