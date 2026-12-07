# Parité scikit-learn du moteur de recrutement

## Pourquoi ce document existe

Le moteur de recrutement de HandWStat est une réimplémentation C# du modèle du
mémoire de master. Le modèle original est écrit en Python sur scikit-learn ;
l'application, elle, n'embarque **aucune** dépendance de machine learning — tout
est recodé à la main dans `Services/Recruitment/` (voir le choix d'architecture
dans `docs/recruitment/FEATURE_MATRIX.md`).

Cela crée un risque précis : « le C# se comporte comme le mémoire » est une
affirmation **invérifiable** tant que les nombres n'ont pas été comparés à ceux
de la vraie bibliothèque. Une erreur d'un facteur `sqrt(n/(n-1))` sur un
écart-type, une distance cosinus mal normalisée ou une convention de silhouette
différente ne font planter aucun test et ne lèvent aucune exception : elles
produisent simplement un classement de joueuses légèrement faux, que personne ne
peut distinguer d'un classement juste en le regardant.

Les tests décrits ici ferment cet écart.

## Où se trouve quoi

| Élément | Chemin |
|---|---|
| Tests de parité | `HandWStat.Tests/Unit/RecruitmentPythonParityTests.cs` |
| Script générateur | `HandWStat.Tests/Fixtures/gen_parity.py` |
| Valeurs de référence gelées | `HandWStat.Tests/Fixtures/recruitment-parity-*.{csv,json}` |

Les fixtures sont copiées dans le répertoire de sortie par `HandWStat.Tests.csproj`
et lues à l'exécution via `AppContext.BaseDirectory`.

## Le jeu de données

Les références proviennent du jeu de données du mémoire, `Data/players_clean.csv`
(201 joueuses, saison 2024-2025), projeté sur les **15 features clusterisées
des joueuses de champ**, dans l'ordre de déclaration de
`RecruitmentFeatureSet.FieldClustered`.

| Feature (code app) | Colonne source | Facteur |
|---|---|---|
| `GOALS_IN_PLAY` | `goals_in_play_60` | 1 |
| `GOALS_7M` | `goals_7m_60` | 1 |
| `ASSISTS` | `assists_60` | 1 |
| `TURNOVERS` | `turnovers_60` | 1 |
| `INTERCEPTIONS` | `interceptions_60` | 1 |
| `SANCTIONS_CONCEDED` | `sanctions_conceded_60` | 1 |
| `OPEN_PLAY_RATE` | `pct_dans_le_jeu` | ×100 |
| `PENALTY_RATE` | `pct_7m` | ×100 |
| `ASSIST_TURNOVER_RATIO` | `ratio_pd/pdb` | 1 |
| `MISSED_SHOTS` | `missed_shots_60` | 1 |
| `MISSED_7M` | `missed_7m_60` | 1 |
| `BLOCKS` | `blocks_60` | 1 |
| `NEUTRALISATIONS` | `neutralisations_60` | 1 |
| `FOULS_PROVOKED` | `offensive_fouls_provoked_60` | 1 |
| `PENALTIES_CONCEDED` | `penalties_conceded_60` | 1 |

Les deux colonnes de pourcentage sont multipliées par 100 : le mémoire les stocke
en fraction 0-1, alors que les features « taux » de l'application sont sur
l'échelle 0-100 de l'API.

**Aucun nom, aucune équipe, aucune date de naissance n'est versionné.** La fixture
ne contient qu'un `player_id` synthétique (index 1-based dans l'ordre canonique
`(joueuses, equipe)`) et les 15 valeurs numériques.

### La découverte sur `PENALTY_RATE`

`pct_7m` est **vide pour 129 des 201 joueuses** du jeu de données du mémoire —
exactement celles qui n'ont jamais tiré de 7 m. C'est, mot pour mot, la règle que
le contrat maison impose déjà :

> `PENALTY_RATE` vaut `null` quand `PenaltyAttempts <= 0` — n'avoir jamais tiré un
> 7 m n'est pas « 0 % de réussite aux 7 m ».
> — `RecruitmentFeatureSet.cs`, C8

Le jeu de données du mémoire **confirme donc indépendamment** cette décision de
conception. La conséquence pratique est importante : écarter les lignes
incomplètes aurait réduit la fixture de 201 à 72 lignes. Le générateur ne le fait
pas. Il reproduit la règle de l'application :

> par colonne, ajuster `StandardScaler` **sur les seules valeurs non nulles** ;
> une valeur nulle devient exactement `0.0`, le z-score de la moyenne de cohorte.

La règle de nullité passe ainsi du statut de déviation non testée à celui
d'affirmation vérifiée.

## Ce qui est comparé — et ce qui ne l'est pas

### Comparé directement à scikit-learn

| Test | Référence scikit-learn | Tolérance |
|---|---|---|
| `StandardScaler_MatchesScikitLearn_OnTheThesisCohort` | `StandardScaler.fit_transform` | 1e-9 abs |
| `StandardScaler_FitParameters_MatchScikitLearn` | `scaler.mean_`, `scaler.scale_` | 1e-9 abs |
| `Similarity_MatchesScikitLearnCosineDistance_OnFixedPairs` | `cosine_distances`, 198 paires | 1e-9 abs |
| `Nearest_ReproducesScikitLearnTopFive_ForEveryAnchor` | `cosine_distances`, 20 ancres × 5 | 1e-9 abs + ids exacts |
| `ComputeCentroids_MatchScikitLearnClusterMeans_OnAForcedPartition` | moyennes de cluster | 1e-9 abs |
| `AssignLabels_MatchScikitLearnArgmin_AgainstReferenceCentroids` | `pairwise_distances_argmin_min` | labels exacts + inertie 1e-9 rel |
| `MeanSilhouette_MatchesScikitLearn_OnAForcedPartition` | `silhouette_score` | 1e-6 abs |

### Délibérément **non** comparé

**L'appartenance aux clusters K-Means.** K-Means++ tire dans un générateur
pseudo-aléatoire, et `System.Random` de .NET et le `Generator` de NumPy sont deux
flux différents. Obtenir des partitions identiques est **impossible**, et exiger
cette égalité serait une fausse affirmation. Ce qui est épinglé à la place, c'est
chaque brique déterministe dont le clustering est construit (standardisation,
distance, étape d'assignation, calcul des centroïdes, silhouette) **plus la
fonction objectif** qu'il minimise :

`Fit_ReportedInertia_IsTheScikitLearnObjective` recalcule, à partir des `Labels`
et `Centroids` que `Fit` a lui-même renvoyés, la somme des distances
euclidiennes au carré au centroïde assigné — la définition exacte de
`inertia_` chez scikit-learn — et exige que l'`Inertia` rapportée lui soit égale.
Aucun nombre Python n'intervient dans ce test : il épingle la *définition*. Une
objectif différent (distances non élevées au carré, moyenne au lieu d'une somme)
le ferait échouer.

### Sur les partitions forcées

Les tests de centroïdes, d'assignation et de silhouette utilisent deux partitions
arbitraires, `player_id % 3` et `player_id % 4`. C'est volontaire : les deux
bibliothèques reçoivent **les mêmes labels**, donc la comparaison porte sur
l'arithmétique et non sur une décision de clustering.

Les deux partitions obtiennent un score de silhouette légèrement **négatif**
(−0,0297 et −0,0245). C'est le résultat attendu pour un découpage arbitraire et ce
n'est **en aucun cas** une affirmation de qualité sur les vrais clusters du
produit.

## Justification des tolérances

| Tolérance | Valeur | Raisonnement |
|---|---|---|
| Générale | 1e-9 abs | Le désaccord observé est de ~1e-14 : NumPy utilise une sommation par paires, le C# accumule dans l'ordre des lignes. Cela laisse cinq ordres de grandeur de marge tout en restant assez serré pour attraper une vraie différence d'algorithme. |
| Silhouette | 1e-6 abs | La silhouette somme 201 rapports de moyennes de distances ; elle accumule plus d'arrondi qu'un z-score isolé. |
| Inertie | 1e-9 **relative** | L'inertie vaut ~2,8e3, donc une borne relative est la seule significative (≈2,8e-6 en absolu). |

La tolérance générale est **discriminante** et non cosmétique : utiliser
l'écart-type d'échantillon au lieu de celui de population décalerait chaque
z-score de `sqrt(201/200) − 1 ≈ 2,5e-3`, soit six ordres de grandeur au-dessus du
seuil.

## Le garde-fou qui rend les autres tests dignes de confiance

`Fixture_ColumnOrder_StillMatchesFieldClusteredDeclarationOrder` compare l'en-tête
de la fixture aux codes de `RecruitmentFeatureSet.Clustered(Field)`, dans l'ordre.

Toutes les comparaisons de ce fichier indexent `FeatureVector.Raw`
**positionnellement**. Si `FieldClustered` était un jour réordonné ou renommé, la
fixture serait silencieusement comparée aux mauvaises colonnes et les tests de
parité continueraient à passer tout en mesurant n'importe quoi. Ce garde-fou
échoue à la place, en nommant l'écart.

## Validation par mutation

Un test qui passe sans pouvoir échouer ne vaut rien. Les 14 tests sont passés au
vert du premier coup, ce qui imposait de vérifier qu'ils discriminent réellement.
Cinq mutations ont été appliquées au code de production, exécutées, puis annulées
(`Services/`, `Models/` et `MauiProgram.cs` vérifiés identiques après coup) :

| Mutation | Échecs | Observation |
|---|---|---|
| Écart-type d'échantillon au lieu de population | 9 / 14 | Attrapé par le scaler, le cosinus, le KNN, les centroïdes, l'assignation. |
| Dénominateur de la silhouette `n−1` au lieu de `n` | 2 / 14 | Attrapé par les deux tests de silhouette, et par eux seuls. |
| `Dist2` ignore la dernière dimension | 3 / 14 | Attrapé par l'assignation **et** par le test d'auto-cohérence de l'inertie. |
| Dénominateur du cosinus `‖a‖ × ‖b‖²` | 2 / 14 | Attrapé par le cosinus et le KNN. |
| Codes `BLOCKS` et `NEUTRALISATIONS` échangés | 7 / 14 | Attrapé par le garde-fou d'ordre, le scaler et K-Means. |

Deux enseignements à conserver :

- **`MeanSilhouette(mod_4)` a survécu à la mutation de l'écart-type** alors que
  `mod_3` l'a attrapée. C'est normal : la silhouette est un rapport de distances,
  donc quasi insensible à une remise à l'échelle presque uniforme. Le test de
  silhouette doit être considéré comme épinglant la *convention* (un singleton
  contribue 0, la moyenne porte sur tous les points) et non la mise à l'échelle.
- **Le test d'auto-cohérence de l'inertie discrimine vraiment**, bien qu'il
  n'utilise aucun nombre Python : il a attrapé la mutation sur `Dist2`.

## Régénérer les références

Prérequis : Python 3.12, NumPy, scikit-learn. Le jeu de données du mémoire n'est
**pas** versionné dans ce dépôt ; il faut le fournir en argument.

```bash
python -E -P HandWStat.Tests/Fixtures/gen_parity.py \
    <chemin>/Data/players_clean.csv \
    HandWStat.Tests/Fixtures
```

`-E -P` empêche l'interpréteur de charger du code depuis le répertoire courant ou
celui du script, le jeu de données étant une donnée externe. Le script n'écrit que
les cinq fichiers `recruitment-parity-*`.

Il affiche le nombre de valeurs non nulles par colonne et avertit si une colonne
devient dégénérée (moins de 2 valeurs, ou écart-type nul) : dans ce cas la
référence ne vaut plus rien pour cette colonne et il faut traiter l'avertissement
avant de committer.

### Provenance de la version actuelle

Enregistrée dans `recruitment-parity-reference.json`, champ `provenance` :

| Champ | Valeur |
|---|---|
| `source_file` | `players_clean.csv` |
| `source_sha256` | `1658efc89f95008f9ae398a27984f03266066adcbece8ed9ef2c19cbae1fdf1a` |
| `cohort_rows` | 201 |
| `python` | 3.12.10 |
| `numpy` | 2.5.5 |
| `scikit_learn` | 1.9.1 |

Le `sha256` est là pour qu'une régénération depuis un fichier source différent
soit visible dans le diff, et non silencieuse.

## Limites connues

1. **Les gardiennes ne sont pas couvertes.** Le jeu de données du mémoire ne porte
   pas les 9 features de gardienne, donc les deux modèles ne sont pas à égalité de
   preuve : seul le modèle joueuses de champ est comparé à scikit-learn. Les
   features gardienne restent couvertes par les tests unitaires ordinaires, mais
   pas par une parité externe.
2. **Les poids de score ne sont pas une référence.** `RecruitmentScoring` n'a pas
   d'équivalent scikit-learn — c'est une somme pondérée propre à l'application.
   Les poids gardienne portent d'ailleurs l'étiquette explicite
   « PRÉRÉGLAGE EXPÉRIMENTAL, PAS un résultat du mémoire ».
3. **La formule de similarité diverge volontairement du mémoire.**
   `KnnIndex` calcule `(1 − d/2) × 100` là où le mémoire calcule `(1 − d) × 100`.
   La formule du mémoire produit des valeurs négatives pour des vecteurs opposés
   (distance ≈ 2 sur données standardisées) et dépasse 100 pour des distances
   proches de 0. La correction est documentée dans `KnnIndex.cs`. Les tests de
   parité comparent la **distance cosinus** sous-jacente, qui est bien celle de
   scikit-learn ; c'est la seule mise à l'échelle finale qui diffère.
4. **Les références sont gelées, pas recalculées.** Une montée de version de
   scikit-learn qui changerait un résultat ne serait pas détectée tant que
   `gen_parity.py` n'est pas relancé.
