# Putters Nocturne — mini-golf

Trois putters originaux créés dans Blender via MCP, assortis aux détails métalliques du billard Nocturne.

| Fichier | Forme | Repère | Triangles |
| --- | --- | --- | ---: |
| `Putter_01_Classic.fbx` | Lame classique, deux faces de frappe | Vert, un trait | 632 |
| `Putter_02_Mallet.fbx` | Maillet en D, face de frappe à l'avant | Bleu, deux traits | 708 |
| `Putter_03_Arcade.fbx` | Tête arrondie gainée, deux faces de frappe | Bordeaux, trois traits | 632 |

Total : **1 972 triangles**, trois meshes indépendants et **un matériau partagé**. Aucun modificateur n'est nécessaire à l'exécution. La géométrie est triangulée ; les UV, normales et tangentes sont exportées.

## Dimensions et prise en main

- Hauteur totale : environ **87,75 cm** ; les trois modèles sont à la même échelle.
- Têtes : largeur de 12,4 à 13,9 cm selon le modèle.
- Poignées : environ 22 cm, section légèrement aplatie à l'avant, relief en texture.
- Chaque FBX est exporté séparément avec son origine **au centre de la prise en main**. Aucun décalage de présentation n'est conservé dans l'export individuel.
- Dans Unity, conserver l'échelle d'import à 1. Pour placer un putter debout sur le sol avec sa rotation d'import, placer son origine à environ **Y = 0,7695 m**.
- Les faces de frappe se trouvent selon l'axe ±Y de Blender, converti en axe ±Z dans Unity. Le maillet utilise sa face plate avant ; la lame et l'arcade disposent de deux faces.
- Une mise à l'échelle uniforme permet de les adapter à un parcours géant.

## Textures et matériaux

Les trois modèles utilisent `Materials/Nocturne_Putters_Atlas.mat`, shader Standard du pipeline intégré, avec quatre fichiers originaux de **1 024 × 1 024 pixels** :

| Carte | Contenu |
| --- | --- |
| `Putters_BaseColor.png` | Couleur, sRGB |
| `Putters_Normal.png` | Relief du grip, stries des faces et brossage du métal ; normal map tangentielle +Y |
| `Putters_MetallicSmoothness.png` | Unity : métal dans le rouge, lissage dans l'alpha ; données linéaires |
| `Putters_ORM.png` | Blender/glTF : rouge neutre à 1, rugosité dans le vert, métal dans le bleu |

Les détails procéduraux de couleur et les normal maps dérivent des mêmes motifs de hauteur. Les rainures et la trame du grip n'ajoutent pas de polygones. Il n'y a pas de bake depuis un modèle high-poly ni d'occlusion ambiante précalculée.

Conserver les fichiers `.meta` : ils règlent le type Normal map, les espaces colorimétriques, les mipmaps et les liens vers le matériau partagé. Un matériau commun réduit les variantes de matériau ; les trois objets restent trois renderers indépendants.

## Sources et contrôles

Dans `ArtSource/Putters` :

- `Putters_Nocturne.blend` : source avec les textures embarquées ; scène des putters active. Les scènes précédentes du billard sont conservées dans ce document, sans modification du fichier source original du billard.
- `Putters_Nocturne.glb` : présentation des trois putters avec matériau PBR et textures intégrées. Le studio et le billard en sont exclus.
- `Putters_Overview.png` et `Putters_Heads_Detail.png` : rendus de contrôle.
- `build_putters.py`, `prepare_unity.py` : scripts sources.
- `mesh_stats.json`, `validation.json`, `fbx_validation.json` : budgets géométriques et vérifications des exports.

Contrôles effectués : inspection visuelle, absence de triangles dégénérés, orientation extérieure des faces de frappe, analyse du GLB et réimport des trois FBX dans Blender pour vérifier les dimensions, UV, triangles et pivots.

Import effectué dans **Unity 2022.3.22f1** : dimensions, pivots, triangles et affectation du matériau avec normal map vérifiés. Les trois prefabs sont dans `Prefabs` ; ils sont présentés avec le billard dans `Assets/Scenes/Nocturne_Models.unity`. Le rapport et le rendu Unity sont dans `ArtSource/Unity`.

Ces fichiers sont des modèles visuels : les composants de prise en main VRChat, les collisions, les rigidbodies et le comportement de frappe restent à configurer dans le projet.
