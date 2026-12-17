# Limites connues de l'onglet Recrutement

État au 2026-12-07. Les défauts listés ici ont été identifiés par une revue
indépendante du code puis **vérifiés un par un contre les données de production**
(payload du 2026-12-06 : `GET api/Stats/players` et
`POST api/Stats/compare/players`, 1521 joueuses).

Ce document ne liste que ce qui **reste**. Six défauts ont été corrigés et ne
figurent pas ici ; voir l'historique git (`git log --grep recruitment`).

---

## Ce qui a été corrigé

| # | Défaut | Commit |
|---|---|---|
| F1 | Une gardienne sans événement d'arrêt enregistré obtenait la **note maximale** sur « buts encaissés » | `2695118` |
| F2 | Un critère de poste ou de club périmé restait actif alors qu'aucun contrôle ne l'affichait | `b75f148` |
| F4 | `0` affiché comme silhouette d'un `k` jamais évalué | `f428314` |
| F5 | `ComputeAxes` résolvait silencieusement une mauvaise population | `539a7ef` |
| F8 | « les 12 meilleures » annoncé alors qu'aucun critère n'est pondéré | `08c1c96` |
| — | La branche de réamorçage de K-Means n'était couverte par **aucun** test | `00c97e0` |

---

## Limites restantes

### L1 — Les gardiennes ne sont pas à égalité de preuve avec les joueuses de champ

Le jeu de données du mémoire ne porte pas les 9 features de gardienne, donc
**seul le modèle joueuses de champ est comparé à scikit-learn**
(`docs/recruitment/PYTHON_PARITY.md`). Les features gardienne sont couvertes par
les tests unitaires ordinaires, pas par une parité externe.

**Conséquence pratique** : une divergence numérique propre au modèle gardienne ne
serait pas détectée par la suite de parité.

**Ce qui limite le risque** : les deux modèles partagent le même standardiseur, la
même distance, le même K-Means et la même silhouette — tous comparés à
scikit-learn. Seules les définitions de features diffèrent, et celles-là sont
testées individuellement.

### L2 — Les poids du score ne sont pas un résultat du mémoire

`RecruitmentScoring` n'a aucun équivalent scikit-learn : c'est une somme pondérée
propre à l'application. Les poids gardienne portent l'étiquette explicite
« PRÉRÉGLAGE EXPÉRIMENTAL, PAS un résultat du mémoire ». Le score est présenté
comme un « score de compatibilité aux critères », jamais comme une mesure du
talent.

### L3 — Une cohorte parfaitement uniforme casse la similarité, avec un message mal attribué

Si **toutes** les joueuses éligibles ont des valeurs identiques sur les 15
features, la matrice standardisée est entièrement nulle. `KnnIndex.Similarity`
renvoie alors `null` pour chaque paire (norme nulle, distance géométriquement
indéfinie — ce qui est le bon choix), le panneau Similarité tombe dans l'état
`NoNeighbor` et affiche « Retirez un filtre pour elargir la recherche » alors
qu'aucun filtre n'est posé.

**Le déclencheur réaliste de ce défaut a été fermé par F1.** Il s'agissait d'une
gardienne dont le bloc gardien est absent : ses 9 features étaient nulles, donc
son vecteur était exactement nul. La porte d'exposition l'exclut désormais de la
cohorte.

**Ce qui reste n'est pas atteignable en pratique.** Pour une joueuse de champ, la
nullité totale est impossible : l'éligibilité garantit
`PlayingTimeMinutes ≥ 120` (mode /60) ou `MatchesPlayed ≥ 5` (mode /match), donc
`NormalizeCount` ne renvoie jamais `null` et les six premières features
(`GOALS_IN_PLAY` … `SANCTIONS_CONCEDED`) sont toujours renseignées. Un vecteur de
norme nulle exigerait qu'une joueuse soit exactement sur la moyenne de cohorte
pour les 15 features simultanément.

**Si cela se produisait malgré tout** : l'écran reste explicite (un état nommé,
pas un nombre faux), le message désigne simplement la mauvaise cause. Non
corrigé car le correctif demanderait un état `SimilarityPanelState` supplémentaire
pour une situation qu'aucune donnée réelle ne produit.

### L4 — `NaN` traverserait les gardes de normalisation

`NormalizeRate` écarte les valeurs négatives (`if (apiRate < 0) return null;`) et
`NormalizeCount` écarte les durées nulles (`if (PlayingTimeMinutes <= 0)`). Or
`NaN < 0` et `NaN <= 0` sont tous deux faux : un `NaN` venu de l'API passerait les
deux gardes et ressortirait en « NaN % » à l'écran.

**Ce qui l'empêche aujourd'hui** : `System.Text.Json` refuse par défaut de
sérialiser `NaN` et `Infinity`, donc l'API renverrait une erreur 500 avant que le
client ne voie la valeur.

**Asymétrie à noter** : `RecruitmentSearch.WithWeight` et `ResolveThresholds`
vérifient explicitement `double.IsFinite`. L'extraction des features, qui est
pourtant l'endroit où les doubles de l'API entrent réellement, ne le fait pas.
Point de durcissement, pas un bloquant.

### L5 — Le timeout HTTP de 90 s est partagé par toute l'application

`MauiProgram.cs` porte le timeout du `HttpClient` partagé à 90 s parce que le
chargement de la cohorte Scouting demande ~43 s mesurées sur le périmètre complet
(`GET players` 10,8 s / 1,8 Mo ; `POST compare/players` 31,8 s / 9,1 Mo pour 1521
ids). `HttpClient.Timeout` est par client et ne peut pas être allongé pour un seul
appel.

**Conséquence** : un hôte réellement injoignable met désormais 90 s à le signaler
**sur toutes les pages**, pas seulement sur Scouting. Les appelants qui doivent
réagir plus vite passent leur propre `CancellationToken`, qui l'emporte toujours.
Le rayon d'impact est applicatif, pas local à la fonctionnalité.

### L6 — Du code défensif inatteignable subsiste

Identifié mais conservé, chaque occurrence étant auto-documentée comme telle :

- `StandardScaler.Transform` n'a **aucun appelant de production** (tests
  uniquement). La fonctionnalité qu'il sert — scorer un vecteur hypothétique —
  n'est pas implémentée.
- `RecruitmentProfilesView.IsPlottable` teste `AxisScores.ContainsKey` alors que
  `ComputeAxes` émet toujours toutes les clés d'axes de sa population : le test
  est vide de sens. Il ne masque plus rien depuis F5, qui fait échouer bruyamment
  le seul cas qu'il prétendait couvrir.
- Le compteur `unplotted` de `BuildPlot` et la note qu'il alimente valent
  toujours 0 dans le chemin `Ready`.
- Plusieurs contrôles de longueur (`MeetsThresholds`, `RecruitmentSimilarity.Search`,
  `Differences`) sont inatteignables pour un modèle construit par le service.

### L7 — `RecruitmentModelService` retient la mémoire d'un périmètre orphelin

Si `Observe()` fixe `_knownKey` sur un nouveau périmètre avant que
`OnScopeChanged` ne se déclenche, le gestionnaire sort en avance et les entrées
`_models` du périmètre précédent ne sont jamais purgées. Elles ne peuvent **jamais
être servies** (chaque entrée est indexée par sa `RawKey`), il s'agit donc de
mémoire retenue : une cohorte plus une matrice standardisée par clé orpheline.

### L8 — Deux assertions restent tautologiques

- `RecruitmentProfilesViewTests` : `ClusterShape(id)` est `((id % 8) + 8) % 8`,
  évalué sur `Enumerable.Range(0, 8)` — l'identité, injective par construction.
  Les assertions voisines sur la couleur, le nom et le tracé sont, elles, réelles
  (elles indexent des tableaux littéraux).
- `RecruitmentFeatureSetTests.All_Goalkeeper_EqualsGoalkeeperClustered` :
  `All(Goalkeeper)` **renvoie l'instance** `GoalkeeperClustered`, donc le test
  compare un objet à lui-même. Conservé comme épingle de contrat, mais il prouve
  moins qu'il ne le laisse croire.

### L9 — Un `throw` est évalué pendant le rendu

`SearchCohortScores` (`Recruitment.razor`) appelle `RecruitmentScoring.Score`,
qui **lève par conception**, depuis un accesseur de propriété évalué pendant le
rendu. Aucun chemin de rendu de cette fonctionnalité n'est protégé par un
`try`/`catch`, et une exception à cet endroit tue le circuit Blazor sans carte
d'erreur — l'équipe l'a déjà payé une fois (voir le commentaire sur
`aria-controls` dans `Recruitment.razor`).

Aucun déclencheur atteignable n'a pu être construit : les deux tables de poids
sont indexées sur la population du modèle **chargé**, et l'éditeur est démonté
pendant `IsBusy`. Point de durcissement.

---

### L10 — Deux `<h1>` sur la page Scouting

`MainLayout.razor` rend `<h1>@CurrentPageTitle</h1>` et `Recruitment.razor` rend
son propre `<h1>Scouting</h1>` : un vrai navigateur en voit donc **deux**, alors
que la page d'accueil n'en a qu'un. Mesuré au navigateur, pas déduit.

**Non corrigé, et volontairement.** Le sélecteur qui met en forme ce titre est
`.studio-scene-heading h1` dans `wwwroot/app.css` — **6 règles, dont 3 en media
query**. Rétrograder la balise en `<h2>` casserait la mise en forme sans toucher
à ce fichier, qui porte des modifications non commitées de l'auteur. Et le motif
est partagé avec `PositionProfiles.razor` : c'est une convention du code, pas un
défaut propre à cette fonctionnalité. Le corriger est un travail de design
system, pas de recrutement.

**Noté aussi** : les onglets inactifs n'ont pas d'`aria-controls`, parce que seul
le panneau actif existe dans le DOM. Pointer vers un identifiant inexistant
serait pire ; l'omission est le choix honnête.

### L11 — La fiche joueuse n'est pas atteignable au clavier pour toutes les joueuses

Le nuage des profils identifie désormais chaque marqueur au survol et ouvre une
fiche détaillée au clic. Les marqueurs font 5 px et ne sont **pas** des contrôles
— 127 points ne sont pas un ordre de tabulation — donc le chemin clavier passe
par les boutons au nom de chaque joueuse sur les cartes de profil.

**L'écart.** Ces cartes listent les **joueuses représentatives** d'un profil et
les joueuses de l'équipe suivie, pas les 127 joueuses tracées. Une joueuse qui
n'est ni représentative ni dans l'équipe suivie a donc un marqueur qui ouvre sa
fiche à la souris, et **aucun bouton** qui l'ouvre au clavier. Constaté en
écrivant `Page_Ready_AMarkerAndAPlayerNameBothOpenAndCloseTheSameSheet` : la
première version du test cliquait un marqueur puis cherchait le bouton du même
nom, et ne le trouvait pas.

**Ce qui est couvert malgré tout.** Les cartes restent le chemin non visuel vers
tout ce que *le nuage* montre — profils, axes, effectifs, représentantes — ce
qu'elles étaient déjà avant cette fonctionnalité. Ce qui n'est pas couvert, c'est
la fiche individuelle d'une joueuse non listée, qui est une information **que le
nuage ne portait pas non plus** auparavant : la fonctionnalité n'a retiré aucun
accès, elle en a ajouté un qui est pour l'instant réservé au pointeur.

**Correction propre, non faite.** Rendre le nuage navigable au clavier : un seul
arrêt de tabulation sur le SVG, puis parcours des marqueurs aux flèches avec
`aria-activedescendant`, le marqueur courant annoncé par la bande de lecture
(qui est déjà un `role="status"`, donc déjà annoncée). C'est le motif usuel pour
un nuage de points accessible. Ce n'est pas fait ici parce que c'est un travail à
part entière, avec sa propre validation au lecteur d'écran, et que l'annoncer
« fait » sans cette validation serait faux.

---

---

## Validation navigateur réelle — ce qui a été vu, et ce qui ne l'a pas été

Effectuée le 2026-12-07 avec Chromium (Playwright) contre
`HandWStat.Web.TestHost` en `HANDWSTAT_VISUAL_FIXTURE=1`, en 1440×900 et
375×812.

**Vérifié dans un vrai navigateur :**

| Contrôle | Résultat |
|---|---|
| Chargement de `/recruitment` | OK, `<h1>` = « Scouting » |
| Circuit Blazor après clic sur **chacun** des trois sous-onglets | **vivant**, aux deux largeurs |
| Exceptions JavaScript | **0** |
| Échecs réseau / réponses non-200 demandées par la page | **0** |
| Erreurs console | 1, identifiée : `/favicon.ico` → 404. Requête par défaut du navigateur ; rien dans l'application n'y fait référence et le TestHost n'en sert pas. Sans rapport avec la fonctionnalité. |
| Carte `AccessRequired` | **vue rendue** (premier passage, sans la fixture d'auth) |
| Carte de cohorte dégénérée « zéro éligible » | **vue rendue** : « Aucune joueuse de champ dans ce perimetre » |
| `TimeCoverage` nulle | **affiche « n/a »**, pas un faux « 0 % » |
| Responsive 375 px | pas de débordement horizontal ; bascules empilées, grille de stats en 2×2, sous-onglets sur une ligne |
| Contrôles de formulaire sans libellé accessible | **0** |
| Images sans `alt` | **0** |
| Boutons sans nom accessible | **0** |
| Sémantique des onglets | `role=tab` + `aria-selected`, l'onglet actif porte `aria-controls` vers un `role=tabpanel` qui référence l'onglet en retour |
| Accès clavier aux sous-onglets | atteints par `Tab` |

**Toujours pas vu rendu dans un navigateur :**

- la carte `ApiError`,
- les trois autres cartes de cohorte dégénérée (trop petite pour clusteriser,
  mono-équipe, gardiennes seules),
- les vues Profils / Similarité / Recherche **peuplées** : le jeu de fixtures du
  TestHost ne contient aucune joueuse de champ dans ce périmètre, donc la page
  s'ouvre sur l'état vide. Les graphes n'ont pas été vus tracés avec des données.

**Pourquoi cette distinction compte.** bUnit ne reproduit pas tout : un
commentaire Razor placé entre deux attributs avait déjà compilé en **nom**
d'attribut, fait échouer `setAttribute`, tué le circuit et figé la page — et les
1629 tests passaient sur une page inutilisable. Seul un vrai navigateur l'avait
révélé. Les tests de rendu réduisent le risque, ils ne le suppriment pas.

**Un faux positif à ne pas rechercher.** Une sonde d'accessibilité signale un
`<h3>` vide dans le bandeau de cohorte. Le texte existe
(`<h3>Partage champ / gardiennes</h3>`) : il est dans un `<details>` replié, et
`innerText` est sensible au layout. Utiliser `textContent` le fait disparaître.
