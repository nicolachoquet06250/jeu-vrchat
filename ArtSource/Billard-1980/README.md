# Billard 1980 — remplacement visuel (2027-01-01)

Source fournie par Nicolas : `Billard-1980.zip` (blend/fbx/glb).
Le modèle intégré au jeu est dans `Assets/Billard_1980/` :

- `Models/Billard-1980.fbx` : version décimée et fusionnée par matériau
  (8 objets), exportée depuis Blender avec `decimate_export.py`.
- `Textures/` : Chene.jpg / Tourne.jpg / Drap.jpg / chene_nor_gl_2k.jpg
  extraites du .blend (Chene ramenée de 4096 à 2048 px).
- `Materials/` : matériaux Unity Standard. Teinte bois = multiplicateur
  linéaire (0.26, 0.21, 0.18) sur les deux matériaux chêne, pour assortir
  le chêne miel (#b97339 en moyenne) au noyer de la pièce (#371a0b) et à
  la plateforme d'accueil, en gardant le veinage lisible.
- `Prefabs/Billard_1980.prefab` : modèle tourné pour que le grand axe
  soit sur X.

## Décimation

374 620 triangles (hors sol studio) → 55 492 triangles.
Ratios Collapse : pieds fuseau cannelé ×0.08 (75 516 → ~6 040 par pied),
réceptacles de poches ×0.25, garnitures cuir ×0.37, ardoise drapée ×0.23,
repères nacre/sertissage ×0.34, patins ×0.25. Le reste inchangé.
Objets ensuite fusionnés par matériau (8 renderers).

## Placement dans la scène (remplacement visuel uniquement)

Instance `Billard_1980_Giant` à l'origine, échelle (7.62, 7.349081, 7.62) :

- tapis 2.00 × 1.00 m → 15.24 × 7.62 m, faces intérieures des bandes à
  x = ±7.62 et z = ±3.81, comme les rails de gameplay existants ;
- dessus du drap (z = 0.762 dans le modèle) à y = 5.60, hauteur de tapis
  du jeu (`clothHeight`) ; pieds au sol y = 0 ;
- extérieur 17.22 × 9.60 m, haut des mains courantes à y ≈ 5.93 ;
- centres des poches du modèle : coins (±7.731, ±3.921), milieux
  z = ±4.328, donc légèrement à l'extérieur des marqueurs de jeu
  (±7.62, ±3.81) et (0, ±3.81) : géométrie réelle du modèle, assumée.

L'ancien `Giant_Billiard_x6/Table` garde son MeshCollider et tout le
gameplay (scripts, rails invisibles, boules, triggers) est inchangé :
seul son MeshRenderer est désactivé. `Assets/Billiard_Nocturne/` est
conservé (boules, matériau/textures de la plateforme d'accueil, mesh du
collider de table).

## Fichiers source

- `Billard-1980.blend` : source d'origine (textures packées).
- `Billard-1980-decimated.blend` : version décimée/fusionnée exportée en FBX.
- `decimate_export.py` : script Blender de décimation + export.
