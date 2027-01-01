# Billard mini-golf géant — accueil VRChat

Scène : `Assets/Scenes/Nocturne_MiniGolf.unity`.

Mise à jour du 19/09/2026 : toutes les corrections s'appliquent désormais à
**PC flat, VR et mobile**. Voir `ArtSource/Game/ALL_PLATFORMS.md`, qui remplace
les restrictions de plateforme décrites plus bas et dans le document VR initial.
Les boules gardent une physique commune de 42,7 mm dans la partie mixte ; leur
apparence est doublée pour tous. Les ajouts comprennent les caches
de poches, bandes invisibles, flèche, étiquettes locales, notification de tour,
placement contraint depuis les grands panneaux, nouvelle partie à tout moment,
taille fixe, saut et prise du putter. PC/mobile utilisent maintenant un HUD à
l'écran (Tab pour le curseur PC). `VRCWorld` porte le `VRCSceneDescriptor`.

Le billard existant est agrandi six fois (17,64 × 10,02 m ; tapis à 4,80 m).
Les six poches portent des repères numérotés. La plateforme circulaire d'accueil
fait 5,60 m de diamètre. Son modèle Blender utilise 2 136 triangles et réutilise
le matériau et les textures PBR du billard.

Le joueur arrive devant trois captures des vrais modèles de putters. Cliquer sur
une carte change sa sélection personnelle ; « Entrer dans le jeu » le téléporte
près de la boule blanche et fait apparaître le putter choisi à portée de main.
« Changer de putter », sur le tapis, ramène à l'accueil.

Chaque joueur conserve son propre putter. Le modèle choisi, sa visibilité, sa
position et son orientation sont synchronisés vers les autres joueurs, y compris
dans le lobby après une sélection. Les répliques distantes ne sont pas saisissables
et ne provoquent pas de collisions supplémentaires. Le propriétaire voit son club
natif sans doublon. 80 emplacements sont prévus ; seuls les changements d'un club
occupé sont envoyés, au maximum 10 fois par seconde, avec interpolation à réception.

Les 16 boules ont un diamètre de 42,7 mm, les mêmes maillages/UV/matériaux que les
modèles d'origine, un collider sphérique et un Rigidbody. Leur déplacement utilise
VRCObjectSync. Une seule autorité conserve leur propriété et calcule tous les coups,
les empochages, les tours et les scores ; les clients demandent un tir sans fournir
de points. L'identité de l'émetteur, son tour et sa proximité de la blanche sont vérifiés.

## Scores et multijoueur

- Chaque boule colorée hors noire rapporte son numéro : **1 à 7 et 9 à 15 points**.
  La blanche ne rapporte rien. **Empocher la noire termine immédiatement la partie
  et fait perdre son tireur**, même avec la blanche ou une colorée dans le même coup.
  Aucun point n'est ajouté pour ce coup terminal. La carte du perdant devient rouge.
- Tous les joueurs ayant cliqué sur « Entrer dans le jeu » participent, dans l'ordre
  d'entrée. Un joueur seul peut aussi jouer. Un empochage valide conserve le tour ;
  un coup sans empochage passe au joueur suivant, sauf bonus encore disponible.
- **Blanche empochée : deux coups pour le joueur suivant**. Un premier coup valide
  sans empochage laisse un second essai. S'il empoche une colorée, il continue mais
  revient à un tour normal : le bonus ne se conserve pas pour un futur raté.
  Une nouvelle blanche passe deux coups au suivant ; les autres fautes terminent le tour.
- Une faute (blanche empochée, boule hors table, absence de contact avec une boule,
  ou aucun empochage et aucune bande après contact) annule les points du coup.
  Les boules empochées pendant ce coup sont replacées ; les points déjà acquis restent.
- Si les 14 colorées hors noire sont toutes empochées, la partie se termine au score :
  **112 points disponibles**.
  Le score le plus élevé gagne ; les égalités sont annoncées. « Nouvelle partie »
  s'active alors pour replacer toutes les boules et remettre les scores à zéro.
- Deux panneaux opposés affichent le pseudo de chaque participant avec ses points
  juste en dessous et le putter choisi. Le joueur dont c'est le tour est surligné.
  Un bandeau permanent affiche **AU TOUR DE [pseudo]**, le nombre de coups restants
  ou le coup en cours. Il est identique pour tous, indépendamment de la page affichée.
  Au-delà de huit participants, les boutons de pagination permettent de tous les voir.
- Les joueurs dans le lobby n'apparaissent pas sur ces panneaux. Revenir au lobby
  masque sa carte mais conserve son score de la partie ; une déconnexion libère
  l'emplacement et retire ce score. Un nouvel arrivant commence à zéro.
- L'état courant est synchronisé pour les arrivées tardives. Si l'hôte quitte
  pendant un coup, le nouvel hôte annule ce coup inachevé sans attribuer de points
  et replace les boules encore en jeu, en conservant les scores précédents.
- Hors tour, les boutons de frappe, visée, puissance et replacement sont désactivés,
  le verrouillage et la charge sont annulés, et les coups PC/VR sont refusés.
  L'autorité réseau refuse également toute demande de tir ou de replacement hors tour.
  Les spectateurs peuvent se déplacer et garder leur putter sans agir sur les boules.

## Effets d'empochage

Une boule numérotée hors noire déclenche une gerbe d'étoiles vertes et dorées avec
un anneau doré au niveau de la poche. La blanche et la noire déclenchent des croix
rouges et une onde rouge. L'échec masque la réussite dans la même poche pour le
même coup ; la noire coupe aussi toutes les célébrations encore visibles.
Les effets signalent l'empochage immédiat ; les points restent jugés à la fin du coup.

L'autorité envoie un événement aux joueurs présents. Les doublons sont ignorés,
les clients ordinaires ne peuvent pas déclencher un faux effet et les nouveaux
arrivants ne rejouent pas les anciens empochages. Les six paires de systèmes sont
réutilisées, sans instanciation pendant la partie : une seule matière sans texture,
trois petits maillages, aucune lumière, ombre ou collision de particules.

## Prise du club et frappe

### Téléphones et tablettes iOS / Android

Le mode tactile affiche un panneau à l'écran, sans touches de clavier nécessaires.
Touchez le putter pour le prendre, approchez la blanche, visez avec la caméra puis
touchez **Verrouiller**. Les boutons **−2° / +2°** permettent un réglage fin ; le
curseur règle la puissance et **Tirer** déclenche un seul coup dans la direction fixée.
Le tir tactile exige le verrouillage pour éviter de modifier la visée en appuyant.
Hors tour ou pendant un coup, les commandes de jeu sont bloquées comme sur PC/VR.

Le panneau s'adapte aux orientations portrait/paysage et laisse des marges pour les
commandes natives. Les zones hors boutons restent disponibles pour déplacer la caméra.
La détection utilise les événements d'entrée du SDK et tient compte des builds mobiles ;
un casque Android conserve l'interface VR. Sur PC tactile, revenir à la souris restaure
le panneau dans le monde. Les cartes du lobby restent accessibles au toucher via VRC UI.

### PC et VR

Sur PC, cliquez sur le putter apparu à votre côté : Auto Hold le conserve en main.
ExactGrip oriente le manche vers le bas, comme un club de golf. Il s'agit de la
prise native VRChat ; aucune animation à deux mains n'est imposée aux avatars.

- Regardez la direction voulue, puis appuyez sur **E** ou sur « Verrouiller / libérer ».
  La ligne devient dorée. Vous pouvez tourner la tête sans changer le prochain tir.
- Maintenez **F** pour doser la puissance puis relâchez pour tirer. Le bouton **TIRER**
  utilise la puissance affichée, réglable avec **− / +**.
- En VR, prenez le club par sa poignée ; sa gâchette verrouille/libère la direction.
  Un mouvement du poignet faisant passer la tête près de la balle déclenche le coup.
  La vitesse du mouvement dose la force ; le verrouillage fixe la direction initiale.
- Restez à moins de 2,1 m de la blanche et attendez que les balles s'arrêtent.
- « Replacer blanche » récupère la blanche lorsqu'elle est tombée dans une poche.

La frappe VR utilise le segment parcouru par la tête entre deux images, un seuil
de vitesse et un délai entre deux coups. Elle rejette les déplacements de type
téléportation, les retours en arrière et les gestes qui passent loin de la balle.
Les colliders du putter n'ajoutent pas un second choc physique à la frappe calculée.
Le verrouillage concerne la direction initiale : les rebonds et collisions restent physiques.

## Protections

Le calque personnalisé 22 `NocturnePlayerSafety` ne collisionne qu'avec Player
et PlayerLocal. Un sol continu couvre notamment les six trous pour les joueurs ;
quatre parois entourent le billard et 32 segments entourent la plateforme.
Le maillage physique du billard conserve ses vraies poches pour les futurs objets
de jeu. Les boules utilisent le calque 23 `NocturneGolfBalls` et ignorent les joueurs,
les putters et les protections invisibles, mais collisionnent avec le billard et
entre elles. Un contrôle local toutes les 0,12 s récupère les joueurs hors limites et
les putters tombés. Le descripteur VRChat fournit aussi un seuil de respawn.

## Matériaux et plateformes mobiles

Les matériaux du billard, des boules, des putters et du décor utilisent
**Nocturne/Mobile/Surface**, en conservant les textures, UV et normal maps.
Ce shader opaque utilise trois textures et une seule passe d'éclairage Forward,
sans passes supplémentaires pour les lumières ponctuelles ni rendu différé.
Les cartes de métal/lissage conservent leurs canaux. La ligne de visée et les particules
utilisent **VRChat/Mobile/Particles/Alpha Blended** ; les textes emploient le shader
**TextMeshPro/Mobile/Distance Field**. Les textures ont des overrides Android/iOS
ASTC 6×6, jusqu'à 2048 pixels, sans modifier leurs fichiers source.

`ArtSource/Game/Before_Mobile_Materials/` conserve les matériaux et réglages d'import
précédents. `mobile-materials-report.json` liste la conversion. Le marqueur
`mobile-build.request` lance une compilation locale des matériaux, textures et police
pour Android et iOS ; `mobile-build-report.json` donne les résultats par plateforme.
Ces bundles de validation ne sont ni une publication du monde ni un test sur appareil.
La compilation des bundles a réussi pour Android (OpenGL ES 3) et iOS (Metal).
Les aperçus `ArtSource/Game/Mobile_Landscape.png` et `Mobile_Portrait.png` montrent
les deux dispositions du panneau. Les événements tactiles sont vérifiés dans ClientSim ;
le confort tactile et les performances doivent encore être essayés sur téléphones réels.

## Sources et maintenance

La salle rétro-gaming est intégrée autour du billard, à l'échelle ×6. Le bouton
**Regarder** de l'accueil donne accès au mode spectateur à taille de salle, avec
retour à l'accueil ou entrée en jeu depuis les deux panneaux muraux. Les
spectateurs ne figurent pas dans les joueurs actifs et ne peuvent pas tirer.
Source Blender, références, dimensions et réglages : `ArtSource/Room/README.md`.
Le générateur `Assets/Editor/NocturneRoomBuilder.cs` configure l'import, les
colliders, les points d'arrivée et les panneaux spectateurs.

- `ArtSource/Platform/Nocturne_Welcome_Platform.blend` : source Blender.
- `ArtSource/Platform/build_platform.py` : construction et rendus via Blender MCP.
- `Assets/NocturneGame/Models/Nocturne_Welcome_Platform.fbx` : modèle importé.
- `Assets/NocturneGame/UI/` : captures Blender des trois putters.
- `Assets/NocturneGame/Scripts/NocturneLobbyController.cs` : comportement UdonSharp.
- `Assets/NocturneGame/Scripts/NocturneGolfController.cs` : visée, puissance, frappe et résistance au roulement.
- `Assets/NocturneGame/Scripts/NocturnePutter.cs` : prise PC/VR et détection des coups de poignet.
- `Assets/NocturneGame/Scripts/NocturneMatchState.cs` : autorité, tours et points par numéro.
- `Assets/NocturneGame/Scripts/NocturneClubReplica.cs` : visibilité et pose des putters distants.
- `Assets/NocturneGame/Scripts/NocturneScoreboard.cs` : cartes pseudo/points et pagination.
- `Assets/NocturneGame/Scripts/NocturneBallContact.cs` : contacts nécessaires au jugement des coups.
- `Assets/Editor/NocturneGolfBuilder.cs` : boules physiques et commandes de tir.
- `Assets/NocturneGame/Scripts/NocturneMobileControls.cs` : interface tactile et orientation.
- `Assets/Editor/NocturneMobileBuilder.cs` : construction du panneau tactile.
- `Assets/Editor/NocturneMobileMaterials.cs` : shaders mobiles et compression par plateforme.
- `Assets/NocturneGame/Shaders/MobileSurface.shader` : surface opaque optimisée, textures et normal maps.
- `Assets/Editor/NocturneMobileBuildVerification.cs` : compilation locale Android/iOS des matériaux.
- `Assets/Editor/NocturneMultiplayerBuilder.cs` : répliques réseau et panneaux de scores.
- `Assets/Editor/NocturneGameBuilder.cs` : génération et validation de la scène.
- `Assets/Editor/NocturnePlayVerification.cs` : vérification explicite avec ClientSim.
- `Assets/Editor/NocturneMultiplayerVerification.cs` : joueurs distants simulés, appels réseau et scores.
- `ArtSource/Game/` : rapports de construction, de test et aperçus Unity.

Menu Unity `Tools > Nocturne > Build giant mini-golf scene` pour régénérer la scène.
Sauvegarder les modifications manuelles avant utilisation : la génération remplace
la scène Nocturne_MiniGolf. Le générateur refuse une scène active non sauvegardée.
Le test automatisé se déclenche en créant `ArtSource/Game/test.request`, Unity ouvert.
Il passe en Play puis revient en édition ; ne pas manipuler le joueur pendant ce test.
Le test multijoueur se déclenche avec `ArtSource/Game/multiplayer-test.request`.
Il simule plusieurs joueurs dans ClientSim et invoque les programmes Udon avec
leurs identités d'appel réseau. Il ne reproduit pas le transport entre plusieurs clients.

Les rapports `multiplayer-test-report.json` et `playtest-report.json` dans
`ArtSource/Game/` consignent les résultats des dernières vérifications ClientSim.
Validation : **72 contrôles multijoueurs/particules et 84 contrôles PC/VR/tactile/spectateur
réussis**, sans erreur d'exécution. Aperçu du tour avec bonus :
`ArtSource/Game/Multiplayer_Turns.png` ; défaite par noire : `ArtSource/Game/Multiplayer_Scores.png`.
Les contrôles couvrent l'accueil, les protections, le
diamètre réel des 16 maillages en rotation, leurs matériaux, la saisie native
ClientSim, les boutons, le verrouillage malgré une rotation du joueur, le mouvement
physique de la blanche, le dosage, la récupération et les coups VR verrouillés/libres.
Les échantillons de déplacement du club VR sont injectés dans le programme Udon
pour vérifier les contacts, les coups manqués, les retours et les sauts de position.
Ces tests ne remplacent pas un essai avec de vrais contrôleurs VR ni un essai
multijoueur dans le client VRChat. ClientSim ne reproduit pas l'IK des mains des avatars.
Le test invoque les événements des boutons ; il ne simule pas les pointeurs d'un casque.
Les contrôles spectateurs vérifient le bouton Regarder, la taille de 9,9 m, les
changements d'avatar/taille, la circulation au sol, l'exclusion des scores et des
tirs, le déplacement local des panneaux, ainsi que la restauration de la taille
et des panneaux au retour, à l'entrée en partie et au respawn.
Les tests multijoueurs vérifient le modèle et la pose d'une réplique distante,
l'exclusion du lobby, les tours de trois joueurs, 1 + 15 = 16 points, les deux coups
après la blanche, la consommation du bonus sur un raté et son annulation sur une
colorée, la défaite immédiate par noire même avec blanche et colorée, les blocages
hors tour, les deux bandeaux publics, les retours au lobby et les arrivées tardives.

Une modification d'échelle demande d'adapter ensemble le tapis, les positions des
poches, les limites, les colliders, le point d'accueil et les téléportations.

Références SDK utilisées :
[VRC UI Shape](https://creators.vrchat.com/worlds/components/vrc_uishape/),
[calques VRChat](https://creators.vrchat.com/worlds/layers/),
[édition UdonSharp](https://udonsharp.docs.vrchat.com/editor-scripting/),
[orientation ExactGrip](https://creators.vrchat.com/worlds/components/vrc_pickup/).
La détection et l'interface tactiles suivent les références
[Mobile Best Practices](https://creators.vrchat.com/platforms/android/android-best-practices/),
[Screen Canvas](https://creators.vrchat.com/worlds/examples/screen-canvas/) et
[VRC Camera Settings](https://creators.vrchat.com/worlds/udon/vrc-graphics/vrc-camera-settings/).
Les boutons ciblent le UdonBehaviour associé. Les panneaux du monde sont en World
Space ; le HUD tactile est en Screen Space Overlay. Ils utilisent le calque Default,
VRCUiShape et GraphicRaycaster. Une validation dans un client VRChat
avec plusieurs utilisateurs et un casque reste nécessaire avant publication.
