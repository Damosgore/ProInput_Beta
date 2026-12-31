# ProInput 0.17.0 — Journal des versions / Changelog

## Remappage des boutons / Button remapping (0.17.0)

**FR**
- **Onglet Remappage** : chaque bouton habituel et chaque gâchette peut devenir un autre bouton, une touche du clavier, un bouton de souris, ou ne rien faire.
  - *Remapper un bouton* : appuyez sur le bouton à changer, puis sur ce qu'il doit faire. Tout peut aussi se choisir dans une liste.
  - Une gâchette remappée sur l'autre garde sa course. Sur un bouton ou une touche, elle compte comme pressée à partir de la moitié.
  - Un appui reste un appui : aucune répétition, aucune suite d'actions. La molette tourne d'un cran par appui.
  - Désactivé par défaut. Il agit seulement quand la manette virtuelle est active. Chaque ligne a son bouton *Réinitialiser*.
  - Les palettes et les autres boutons en plus ne sont pas concernés.
- **Visite guidée** : des bulles pour les onglets Remappage et Overlay.
- **Overlay pour OBS** : une pastille de couleur garde sa couleur quand la souris passe dessus.

**EN**
- **Remapping tab**: each usual button and each trigger can become another button, a keyboard key, a mouse button, or do nothing.
  - *Remap a button*: press the button to change, then what it must do. Everything can also be chosen in a list.
  - A trigger remapped to the other one keeps its travel. On a button or a key, it counts as pressed from half way.
  - One press stays one press: nothing is repeated, no series of actions. The wheel turns by one notch per press.
  - Off by default. It only works while the virtual controller is on. Each line has its own *Reset* button.
  - Paddles and other extra buttons are not concerned.
- **Guided tour**: bubbles for the Remapping and Overlay tabs.
- **Overlay for OBS**: a colour keeps its colour when the mouse is over it.

## Onglet Test et overlay pour OBS / Test tab and overlay for OBS (0.16.0)

**FR**
- **Onglet Test**, à la place de *Mesures*. Quatre tests mesurent la manette telle qu'elle est, avant tout réglage, et le cinquième mesure le temps ajouté par ProInput. Chaque résultat s'enregistre en image, avec le nom de la manette.
  - *Polling rate* : fréquence moyenne et médiane, régularité, intervalles longs. La fréquence conseillée s'applique d'un clic. Ce test remplace celui de l'onglet Réglages.
  - *Circularité* : avec un joint torique autour du stick, ou au bord. Le tracé est comparé à un cercle parfait, avant et après la calibration de ProInput.
  - *Résolution et linéarité* : trois poussées lentes. Nombre de positions réelles une fois le bruit retiré, linéarité, plus petit pas, zone morte interne et trous. La médiane des 10 derniers tests est gardée pour chaque manette.
  - *Bruit des sticks* : 10 secondes sans rien toucher. Le bruit des quatre axes s'affiche à la même échelle, et un axe nettement plus bruité que les autres est signalé.
- **Overlay pour OBS**, dans son propre onglet : la manette et vos appuis en direct dans vos vidéos et vos streams. Manette Xbox, PS4 ou PS5, noire ou blanche, en 3D ou en dessin, avec la couleur des appuis de votre choix. Un seul fichier à ajouter dans OBS. Accessible seulement depuis votre PC, éteint par défaut. Visuels : Claude.
- **Nouvel ordre des onglets** : Accueil, Profils, Réglages, Calibration, Test, Overlay, Diagnostic, Paramètres.
- **Visite guidée** : de nouvelles bulles pour le réglage guidé, les codes de partage, les raccourcis de profil, le profil par jeu, les filtres, le test de santé et l'onglet Test. Si vous avez déjà fait la visite, seules les nouvelles s'affichent, une fois.
- **Vérification de la visibilité** : elle regarde aussi Raw Input, une voie que HidHide ne filtre pas.
- **Activation plus rapide** des manettes dont une partie n'a pas de pilote Windows.

**EN**
- **Test tab**, in place of *Measure*. Four tests measure the controller as it is, before any setting, and the fifth measures the time ProInput adds. Each result can be saved as a picture, with the name of the controller.
  - *Polling rate*: average and median rate, regularity, long gaps. The rate advised is applied with one click. This test replaces the one of the Tuning tab.
  - *Circularity*: with an O-ring around the stick, or along the edge. The outline is compared with a perfect circle, before and after ProInput's calibration.
  - *Resolution and linearity*: three slow pushes. Number of real positions once the noise is removed, linearity, smallest step, built-in dead zone and holes. The median of the last 10 tests is kept for each controller.
  - *Stick noise*: 10 seconds without touching anything. The noise of the four axes is shown on the same scale, and an axis clearly noisier than the others is pointed out.
- **Overlay for OBS**, in a tab of its own: the controller and what you press, live in your videos and streams. Xbox, PS4 or PS5 controller, black or white, 3D or drawn, with the colour of the presses you like. A single file to add in OBS. Reachable only from your PC, off by default. Pictures: Claude.
- **New order of the tabs**: Home, Profiles, Tuning, Calibration, Test, Overlay, Diagnostics, Settings.
- **Guided tour**: new bubbles for guided tuning, share codes, profile shortcuts, the profile per game, the filters, the health test and the Test tab. If you already followed the tour, only the new ones are shown, once.
- **Visibility check**: it also looks at Raw Input, a way that HidHide does not filter.
- **Quicker activation** of controllers that have a part without a Windows driver.

## Installation guidée, codes de partage, profils par jeu, santé des sticks / Guided installation, share codes, profiles per game, stick health (0.15.0)

**FR**
- **Manettes virtuelles restantes** : après un arrêt brutal, une ancienne manette virtuelle pouvait rester dans Windows et ne plus jamais partir. Les jeux voyaient alors une manette de trop. ProInput supprime désormais toutes celles qui restent, au démarrage et avec « Corriger automatiquement », et retire la sienne quand Windows s'arrête. Il ne touche à rien si un autre programme utilise le même pilote.
- La vérification ne confond plus une manette virtuelle restante avec votre vraie manette, et le rapport de diagnostic les liste toutes.
- **Installation guidée** : un seul bouton installe les deux composants nécessaires. Si un redémarrage est utile, ProInput se rouvre ensuite à la bonne étape. Une installation incomplète est signalée sur l'Accueil.
- **Réglage guidé** (onglet Réglages) : une question à la fois, avec comparaison avant / après. Pour la zone morte, une vue agrandie montre où chaque stick s'arrête une fois lâché.
- **Codes de partage** (onglet Profils) : copiez un profil dans un message, ou collez celui d'un ami. Contenu affiché avant l'ajout, sans la calibration ni les fréquences.
- **Changer de profil avec la manette**, par exemple Select + une direction, et **un profil par jeu**. La manette vibre autant de fois que le numéro du profil choisi. Rien n'est actif tant que vous n'avez rien choisi.
- **Test de santé des sticks** (onglet Diagnostic) : tremblement, retour au centre, course, sauts et rebond, avec un historique par manette.
- **Calibration** : pendant le centrage, poussez le stick jusqu'à sa butée physique, dans chaque direction. ProInput mesure où s'arrête une poussée normale, ce qui permet une marge plus petite pour le contour circulaire. Les calibrations enregistrées ne changent pas. Après une nouvelle calibration, ProInput propose de refaire la mesure d'asymétrie avec le joint.
- **Filtres** anti-tremblements et anti-rebond, en mode avancé, désactivés par défaut. Une vue très agrandie montre le tremblement de chaque stick, avant et après le filtre.
- La forme « Carré progressif » s'appelle maintenant **Hybride**. Son comportement est le même.

**EN**
- **Leftover virtual controllers**: after a sudden stop, an old virtual controller could stay in Windows and never go away. Games then saw one controller too many. ProInput now removes all of them, at start and with "Fix automatically", and removes its own when Windows shuts down. It touches nothing if another program uses the same driver.
- The check no longer takes a leftover virtual controller for your real one, and the diagnostic report lists them all.
- **Guided installation**: a single button installs the two components needed. If a restart is needed, ProInput then opens again at the right step. An incomplete installation is shown on Home.
- **Guided tuning** (Tuning tab): one question at a time, with a before / after comparison. For the dead zone, a magnified view shows where each stick stops once let go.
- **Share codes** (Profiles tab): copy a profile into a message, or paste a friend's. The content is shown before it is added, without the calibration or the rates.
- **Change profile with the controller**, for instance Select + a direction, and **one profile per game**. The controller vibrates as many times as the number of the chosen profile. Nothing is active until you choose something.
- **Stick health test** (Diagnostics tab): jitter, return to centre, travel, jumps and rebound, with a history for each controller.
- **Calibration**: while centring, push the stick to its physical stop, in each direction. ProInput measures where an ordinary push stops, which allows a smaller margin for the circular outline. Saved calibrations do not change. After a new calibration, ProInput suggests measuring the asymmetry with the ring again.
- Anti-jitter and anti-rebound **filters**, in advanced mode, off by default. A highly magnified view shows the trembling of each stick, before and after the filter.
- The "Progressive square" shape is now called **Hybrid**. It behaves the same.

## Contour circulaire : marge réglable / Circular outline: adjustable margin (0.14.2)

**FR**
- Calibration, « Contour extérieur circulaire » : nouveau réglage **Marge avant la butée**. Si le stick n'atteint pas le bord du cercle à certains endroits, augmentez-la : pas besoin de recalibrer. La sortie de chaque stick s'affiche en direct pour la régler.
- La marge passe de 1 à 2 % pour les nouvelles calibrations. Celles déjà enregistrées gardent 1 % tant que vous ne la changez pas.
- Mises à jour : « Ouvrir la page de téléchargement » ouvre la page de la dernière version, et non la liste.

**EN**
- Calibration, "Circular outer outline": new **Margin before the stop** setting. If the stick does not reach the edge of the circle in some places, raise it: no need to calibrate again. The output of each stick is shown live to help.
- The margin goes from 1 to 2% for new calibrations. Those already saved keep 1% until you change it.
- Updates: "Open the download page" opens the page of the newest version, not the list.

## Contour circulaire sans zone morte externe / Circular outline without an outer dead zone (0.14.1)

**FR**
- Calibration, « Contour extérieur circulaire » : nouvelle méthode **Toute la course**. La sensibilité est corrigée dans chaque direction, et 100 % est atteint quand le stick touche sa butée (à 1 % près). Avant, ce qui dépassait était coupé : la fin de la course ne servait à rien dans ces directions, souvent les diagonales.
- L'ancienne méthode reste disponible sous le nom **Couper ce qui dépasse**. Les calibrations déjà enregistrées la gardent : un clic suffit pour changer, sans recalibrer. Les nouvelles calibrations proposent « Toute la course ».
- Certaines manettes arrêtent elles-mêmes leurs axes à 100 % avant la butée : ProInput le détecte, le signale, et ne corrige alors que la deuxième moitié de la course, l'intérieur étant déjà régulier.

**EN**
- Calibration, "Circular outer outline": new **Whole travel** method. The sensitivity is corrected in each direction, and 100% is reached when the stick touches its stop (within 1%). Before, what went beyond was cut: the end of the travel did nothing in those directions, often the diagonals.
- The previous method stays available as **Cut what goes beyond**. Calibrations already saved keep it: one click changes it, without calibrating again. New calibrations suggest "Whole travel".
- Some controllers stop their axes at 100% by themselves before the physical stop: ProInput detects it, says so, and then only corrects the outer half of the travel, as the inside is already even.

## Visite guidée, taille du texte, couleurs pour daltoniens, mises à jour / Guided tour, text size, colour-blind palettes, updates (0.14.0)

**FR**
- **Visite guidée** : la première fois que vous ouvrez ProInput ou un onglet, des bulles expliquent chaque réglage l'un après l'autre. « Suivant » et « Précédent » pour avancer, « Ignorer » ou Échap pour quitter. Le bouton « Visite guidée » de l'Accueil la relance quand vous voulez.
- **Taille du texte** : 90, 100, 115, 130 ou 150 %, dans Paramètres. Les boutons et les graphes suivent, la fenêtre s'agrandit si besoin.
- **Couleurs pour daltoniens** : deux palettes (rouge-vert et bleu-jaune) pour les graphes des sticks et les messages, dans Paramètres.
- **Mises à jour** : ProInput prévient quand une nouvelle version est publiée sur GitHub. « Mettre à jour » la télécharge, vérifie son empreinte SHA-256, l'installe et rouvre ProInput. Rien ne s'installe sans votre accord et la recherche automatique se désactive dans Paramètres.
- Les rangées de boutons passent à la ligne quand la fenêtre est étroite.

**EN**
- **Guided tour**: the first time you open ProInput or a tab, bubbles explain each setting one after the other. "Next" and "Back" to move, "Skip" or Escape to leave. The "Guided tour" button on Home starts it again whenever you like.
- **Text size**: 90, 100, 115, 130 or 150%, in Settings. Buttons and graphs follow, and the window grows if needed.
- **Colour-blind palettes**: two palettes (red-green and blue-yellow) for the stick graphs and the messages, in Settings.
- **Updates**: ProInput tells you when a new version is published on GitHub. "Update" downloads it, checks its SHA-256 fingerprint, installs it and reopens ProInput. Nothing is installed without your consent, and the automatic check can be turned off in Settings.
- Rows of buttons wrap when the window is narrow.

## Nouvelles couleurs / New colours (0.13.5)

**FR**
- Fond presque noir, cartes bleu nuit, couleurs plus vives, graphes des sticks compris.
- Les cases cochées, les sliders et les barres de progression prennent le turquoise de ProInput au lieu de la couleur d'accentuation de Windows. Rien ne change en mode contraste élevé.

**EN**
- Near-black background, midnight-blue cards, more vivid colours, stick graphs included.
- Ticked boxes, sliders and progress bars use ProInput's turquoise instead of the Windows accent colour. Nothing changes in high-contrast mode.

## Mesure de latence plus fidèle / More faithful latency measurement (0.13.4)

**FR**
- Le test de latence lit les manettes depuis un programme séparé, comme un jeu. Il les lisait depuis ProInput lui-même, à côté de la boucle qu'il mesurait, ce qui la ralentissait et gonflait le résultat : sur un portable à 4 cœurs, environ 0,9 ms et des pics de plus de 20 ms affichés, pour 0,3 ms et 0,7 ms au plus en réalité.
- Le test ne confond plus la manette de test et la manette émulée quand Windows les numérote dans l'autre ordre.
- Le fichier exporté contient les réglages du test, le processeur, l'alimentation, et le rythme de la boucle pendant le test seulement.

**EN**
- The latency test reads the controllers from a separate program, as a game does. It used to read them from ProInput itself, beside the loop it measured, which slowed it down and inflated the result: on a 4-core laptop, about 0.9 ms with spikes over 20 ms shown, for 0.3 ms and 0.7 ms at most in reality.
- The test no longer mixes up the test pad and the emulated pad when Windows numbers them the other way round.
- The exported file holds the settings of the test, the processor, the power supply, and the pace of the loop during the test only.

## Calibration guidée en une seule carte / Guided calibration in one card (0.13.2)

**FR**
- Le bouton « Lancer la calibration », les graphes, le résultat et les corrections à appliquer sont réunis dans la même carte. La barre de progression n'apparaît que pendant la calibration.

**EN**
- The "Start calibration" button, the graphs, the result and the corrections to apply are now in the same card. The progress bar only shows during the calibration.

## Mesure d'asymétrie plus lisible / Clearer asymmetry measurement (0.13.1)

**FR**
- La carte Asymétrie a ses propres graphes, à côté des boutons. Les tracés et les résultats d'un stick restent affichés pendant la mesure de l'autre, jusqu'à ce que la correction soit appliquée.
- Les 3 mesures d'un stick se superposent, chacune avec sa couleur, et un compteur indique où l'on en est.
- Un message s'affiche après chaque mesure : enregistrée ou non, pourquoi, et quoi faire ensuite. La mesure suivante se lance depuis ce message.
- Un joint d'une autre épaisseur est refusé au milieu d'une série, car la moyenne serait fausse. Une fois la correction appliquée, il sert au contraire à la vérifier à une autre inclinaison.

**EN**
- The Asymmetry card has its own graphs, next to the buttons. The outlines and results of one stick stay on screen while the other one is measured, until the correction is applied.
- The 3 measurements of a stick are drawn on top of each other, each in its own colour, with a counter.
- A message appears after each measurement: saved or not, why, and what to do next. The next measurement starts from that message.
- A ring of another thickness is refused in the middle of a series, because the average would be wrong. Once the correction is applied, it is used to check it at another tilt.

## Nouvelle calibration des sticks / New stick calibration (0.13.0)

**FR**
- **Centre plus précis** : un stick ne revient jamais exactement au même point. La calibration guidée le fait revenir depuis 8 directions et prend la moyenne. L'étape peut être passée.
- **3 tours au lieu d'une durée** : la mesure du contour attend 3 tours complets de chaque stick, ensemble ou l'un après l'autre. Un aller-retour ne compte pas, et un tour de plus est demandé si une direction manque.
- **Trois corrections indépendantes** : corriger le centre (sans zone morte ajoutée), rendre le contour extérieur parfaitement circulaire (utile en mode Raw), appliquer la zone morte recommandée.
- **Calibrations nommées, une par manette** : elles ne sont plus dans les profils et s'appliquent quel que soit le profil. ProInput reprend celle de la manette branchée. Choix possible sur les pages Accueil et Calibration. Les calibrations déjà enregistrées dans vos profils sont reprises au premier lancement.
- **Asymétrie (expérimental)** : avec un joint torique d'environ 1 mm autour de la tige, ProInput mesure la déformation du cercle à mi-course et peut la corriger.
- Rapport de diagnostic : calibration en cours.

**EN**
- **More precise centre**: a stick never comes back to exactly the same point. The guided calibration brings it back from 8 directions and takes the average. The step can be skipped.
- **3 turns instead of a timer**: measuring the outline waits for 3 full turns of each stick, together or one after the other. Going back and forth does not count, and one more turn is asked when a direction is missing.
- **Three independent corrections**: correct the centre (no dead zone added), make the outer outline perfectly circular (useful in raw mode), apply the recommended dead zone.
- **Named calibrations, one per controller**: they are no longer stored in the profiles and apply whatever the profile. ProInput takes the one of the connected controller. It can be chosen on the Home and Calibration pages. Calibrations already stored in your profiles are taken over at the first start.
- **Asymmetry (experimental)**: with an O-ring of about 1 mm around the stem, ProInput measures how far the circle is deformed at mid travel and can correct it.
- Diagnostic report: calibration in use.

## Manettes virtuelles PlayStation qui restaient / Virtual PlayStation pads left behind (0.12.8)

**FR**
- Une manette virtuelle DualShock 4 ou DualSense n'était souvent pas supprimée à l'arrêt, et chaque activation en ajoutait une. Cause : ProInput la gardait lui-même ouverte pendant qu'il demandait à Windows de la supprimer. Il la lâche maintenant avant. L'activation et l'arrêt sont aussi plus rapides (jusqu'à une dizaine de secondes perdues avant).
- Les manettes virtuelles laissées par une ancienne version ou un plantage sont supprimées au lancement de ProInput, et par ProInput Recovery.
- Une manette virtuelle PlayStation restante pouvait être prise pour la vraie manette : ProInput la lisait à la place de la vraie, et les jeux voyaient deux manettes. Elle n'est plus jamais proposée ni ouverte, ni masquée.
- Rapport de diagnostic : liste des manettes virtuelles PlayStation présentes.

**EN**
- A virtual DualShock 4 or DualSense was often not removed when stopping, and each activation added one more. Cause: ProInput itself kept it open while asking Windows to remove it. It now lets go first. Starting and stopping are faster too (up to about ten seconds were lost before).
- Virtual pads left by an older version or a crash are removed when ProInput starts, and by ProInput Recovery.
- A leftover virtual PlayStation pad could be taken for the real one: ProInput read it instead of the real pad, and games saw two pads. It is never offered, opened or hidden any more.
- Diagnostic report: list of the virtual PlayStation pads present.


## Applications qui voient la vraie manette / Apps that see the real pad (0.12.7)

**FR**
- À l'activation, ProInput signale les applications que HidHide autorise à voir la vraie manette (jeux, Steam, launchers… souvent ajoutés pour DS4Windows) : chacune voit deux manettes, et Steam autorisé recrée la vraie manette via Steam Input. Une fenêtre (une fois par lancement) explique comment les retirer dans HidHide Configuration Client. ProInput ne modifie jamais cette liste lui-même.
- Le rapport de diagnostic liste ces applications.

**EN**
- On activation, ProInput reports the applications HidHide allows to see the real pad (games, Steam, launchers… often added for DS4Windows): each one sees two pads, and an allowed Steam re-creates the real pad through Steam Input. A dialog (once per run) explains how to remove them in HidHide Configuration Client. ProInput never changes that list itself.
- The diagnostic report lists these applications.


## HidHide manquant, activation automatique / Missing HidHide, auto-activation (0.12.6)

**FR**
- Quand HidHide n'est pas installé, une fenêtre le dit clairement à l'activation (y compris l'activation automatique) et renvoie à la page Accueil pour l'installer : sans lui, les jeux voient deux manettes. Avant, l'activation automatique ne l'affichait nulle part.
- L'activation automatique comptait parfois une activation réussie comme un échec (« Auto-activate did not start the virtual pad ») et s'arrêtait après deux fois. Elle attend maintenant que la manette virtuelle soit réellement signalée, et affiche ses avertissements.

**EN**
- When HidHide is not installed, a dialog says so clearly on activation (auto-activation included) and points to the Home page to install it: without it, games see two pads. Auto-activation used to show this nowhere.
- Auto-activation sometimes counted a working start as a failure ("Auto-activate did not start the virtual pad") and gave up after two. It now waits until the virtual pad is really reported, and shows its warnings.


## Correctif masquage / Hiding fix (0.12.5)

**FR**
- Corrige une régression de la 0.12.3 et 0.12.4 : presque tous les périphériques d'une vraie manette étaient pris pour ceux d'une manette virtuelle (tous les périphériques du PC descendent de `ROOT\ACPI_HAL`), donc laissés visibles. Résultat : deux manettes visibles, surtout pour les manettes XInput (Vader 5S Pro en filaire, manettes Xbox…). Seuls les nœuds de la manette virtuelle de ProInput (ou d'un bus ViGEm) sont maintenant exclus.

**EN**
- Fixes a 0.12.3 and 0.12.4 regression: almost every device of a real pad was taken for a virtual pad's (every device of the PC descends from `ROOT\ACPI_HAL`) and left visible. Result: two pads visible, mostly for XInput pads (wired Vader 5S Pro, Xbox pads…). Only the nodes of ProInput's virtual pad (or of a ViGEm bus) are excluded now.


## Manettes déjà en attente de redémarrage / Pads already waiting for a restart (0.12.4)

**FR**
- Une manette que Windows a déjà marquée « redémarrage du PC nécessaire » (laissée ainsi par un ancien `pnputil`, code 3010) n'est plus jamais redémarrée : un nouveau redémarrage échouait ou l'arrêtait pour de bon. Elle reste en marche et ProInput demande de la rebrancher une fois.
- Plus aucun recours à `pnputil` pour redémarrer une manette : si Windows refuse, rien n'est touché.
- Une manette DualShock 4 de première génération (054C:05C4) est un périphérique USB à interface unique : son nœud USB n'est plus jamais redémarré.

**EN**
- A pad Windows already marked "PC restart required" (left so by an earlier `pnputil`, exit 3010) is never restarted again: a new restart failed or stopped it for good. It keeps running and ProInput asks for one replug.
- `pnputil` is no longer used to restart a pad at all: if Windows refuses, nothing is touched.
- A first-generation DualShock 4 (054C:05C4) is a single-interface USB device: its USB node is never restarted any more.


## Manette perdue après l'arrêt, double manette / Pad lost after stopping, double pad (0.12.3)

**FR**
- Le redémarrage des périphériques de la manette (nécessaire pour que le masquage s'applique) ne passe plus d'abord par `pnputil /restart-device`. Quand Windows utilisait la manette, pnputil l'arrêtait quand même et la laissait en attente d'un redémarrage du PC (code 3010, « code 14 » dans le Gestionnaire de périphériques) : la manette disparaissait, y compris après l'arrêt de ProInput. ProInput demande maintenant le retrait à Windows ; s'il est refusé, rien n'est arrêté, la manette continue de fonctionner et ProInput demande de la débrancher puis rebrancher une fois. Le journal indique qui a refusé.
- Avant ce redémarrage, ProInput ferme aussi les accès que SDL garde ouverts sur les manettes PlayStation (et autres manettes lues en HID) : c'était ProInput lui-même qui bloquait le redémarrage.
- Seuls les nœuds utiles sont redémarrés : collections HID et interfaces de la manette. Plus jamais l'audio d'une DualSense/DualShock 4, le périphérique USB lui-même ni la liaison Bluetooth.
- Une manette virtuelle PlayStation a le même VID/PID que la vraie : ses propres nœuds pouvaient être masqués avec la vraie manette (jeux sans aucune manette, ou deux manettes). Ils sont maintenant exclus, et les entrées de ce type laissées par une version précédente sont retirées de la liste HidHide.
- À l'arrêt, au démarrage après une session interrompue et dans ProInput Recovery : les nœuds de la manette restés arrêtés sont relancés ; si Windows exige un rebranchement, un message le dit.
- Rapport de diagnostic : état de chaque nœud de la manette (démarré, arrêté, code de problème, virtuel) et redémarrages refusés.

**EN**
- Restarting the pad's devices (needed for the hide to apply) no longer goes through `pnputil /restart-device` first. When Windows was using the pad, pnputil stopped it anyway and left it waiting for a PC restart (exit 3010, "code 14" in Device Manager): the pad vanished, also after ProInput was stopped. ProInput now asks Windows for the removal; if it is refused nothing is stopped, the pad keeps working and ProInput asks for one replug. The log says who refused.
- Before that restart ProInput also closes the handles SDL keeps open on PlayStation pads (and other pads read as HID): ProInput itself was blocking the restart.
- Only useful nodes are restarted: HID collections and the pad's interfaces. Never the audio of a DualSense/DualShock 4, the USB device itself or the Bluetooth link.
- A virtual PlayStation pad has the real pad's VID/PID: its own nodes could be hidden along with the real pad (games with no pad at all, or two pads). They are now excluded, and such entries left by an earlier version are removed from the HidHide list.
- When stopping, when starting after an interrupted session and in ProInput Recovery: pad nodes left stopped are started again; when Windows needs a replug, a message says so.
- Diagnostic report: state of each node of the pad (started, stopped, problem code, virtual) and refused restarts.


## Résolution comptée sur l'axe complet / Resolution counted over the full axis (0.12.2)

**FR** — N bits = 2^N positions sur tout l'axe, d'une extrémité à l'autre (8 bits : 256 positions, 128 de chaque côté du centre), la façon habituelle d'exprimer la résolution d'un axe. Jusqu'à 0.12.1, ProInput comptait 2^N positions du centre au bord : à nombre de bits égal, la résolution est donc deux fois plus grossière qu'avant. Les profils enregistrés gardent leur nombre de bits (ils deviennent deux fois plus grossiers) ; la plage proposée reste 6 à 12 bits ou native ; les préréglages « 8 bits » et « Damos » sont désormais de vrais 8 bits.

**EN** — N bits = 2^N positions over the whole axis, end to end (8 bits: 256 positions, 128 per side), the usual way an axis resolution is stated. Up to 0.12.1 ProInput counted 2^N from the centre to the edge, so the same number of bits is now twice as coarse. Saved profiles keep their number of bits; the offered range stays 6–12 bits or native; the "8-bit" and "Damos" presets are now true 8-bit.

## Publication / Public release (0.12.1)

**FR** — ProInput devient open source sous licence GPL-3.0. Ajouts : licence et mentions tierces de .NET (runtime, WPF, Windows Forms), crédits HidHide complets, mention de non-affiliation, README public ; l'installateur affiche la licence GPL puis les mentions tierces ; « À propos » indique la licence et l'adresse du code source.

**EN** — ProInput is now open source under the GPL-3.0. Added: .NET runtime/WPF/Windows Forms licence and third-party notices, complete HidHide credits, non-affiliation notice, public README; the installer shows the GPL then the third-party notices; "About" gives the licence and the source code address.

## Lot B : remaniement du code / Code restructuring (0.12.0)

**FR** — Aucun changement de fonctionnement visible.
- Projets, dossiers et espace de noms renommés de RLInputLab en **ProInput** (`src/ProInput.Core`, `src/ProInput.App`, `tests/ProInput.Tests`). Le dossier de données (`%LOCALAPPDATA%\RLInputLab`) et le verrou d'instance unique gardent leur ancien nom : les réglages, profils et journaux sont conservés.
- `Bridge.cs` et `Session.cs` découpés par thème (source, manette virtuelle, vibration, boucle ; profils, activation, HidHide).
- Réglages enregistrés par thème (version 6 : General, Pad, Hiding, Virtual, Performance, Diagnostics). Un fichier de réglages d'une version précédente est converti automatiquement. Revenir à une version antérieure à 0.12.0 remettrait les réglages par défaut (les profils ne sont pas concernés).
- Compilation automatique : actions GitHub à jour (Node.js 24).

**EN** — No visible behaviour change: projects and namespace renamed to ProInput (data folder and single-instance mutex keep their old name), Bridge/Session split by theme, settings saved by theme (v6, older files converted automatically; going back to a version before 0.12.0 resets the settings, not the profiles), CI actions updated.

## Masquage des manettes vues comme « Xbox générique » / Generic Xbox identity (0.11.1)

**FR** — Quand SDL présente une manette XInput comme « Xbox One Controller » 045E:02FF (identité générique, sans son vrai VID/PID), aucun périphérique ne correspondait et rien n'était masqué : la vraie manette restait visible à côté de la virtuelle. ProInput lit maintenant la vraie identité du slot XInput (XInputGetCapabilitiesEx) et masque celle-là ; s'il n'y arrive pas, un message l'explique au lieu d'activer sans masquer. Les redémarrages de périphériques débranchés (pnputil code 1167) tiennent en une ligne du journal.

**EN** — When SDL reports an XInput pad as the generic 045E:02FF, nothing matched and nothing was hidden. ProInput now reads the slot's real VID/PID through XInputGetCapabilitiesEx and hides that; if it cannot, a message says so. Restarts of unplugged devices (pnputil 1167) are summarised in one log line.

## Lot A (0.11.0)

**FR**
- **Sortie Automatique** : à partir de 4000 Hz en lecture, au plus 2000 envois par seconde (un changement de bouton part toujours tout de suite). Pour envoyer davantage, choisir 4000 ou 8000 Hz en sortie. Avec une sortie fixe au-dessus de 2000 Hz, un avertissement propose « Passer la sortie à 2000 Hz ».
- **Onglet cadence réorganisé** : d'abord le test de fréquence, puis les fréquences, les mesures, et les *Options expertes* repliées (mode avancé).
- **Réglages → Manette virtuelle** : bouton « Appliquer maintenant » quand le type choisi diffère de la manette virtuelle active (HidHide n'est pas touché ; en cas d'échec, l'ancien type est relancé).
- **Diagnostic** : option « Rapport automatique en cas de ralentissements » (désactivée par défaut) : au moins 20 ralentissements en une minute → rapport anonymisé `reports\auto-report-…txt`, au plus un toutes les 15 min, 5 gardés.
- **Option experte « Lecture SDL dans un thread séparé »** (désactivée par défaut, manettes HID uniquement) : la mise à jour SDL ne bloque plus la boucle. Expérimental, à comparer avec le rapport de diagnostic.
- Le thread d'entrée n'alloue plus rien pour l'interface ; les erreurs gérées sont maintenant écrites dans le journal.

**EN** — Automatic output capped at 2000 reports/s from a 4000 Hz read rate (button changes never wait); "Set output to 2000 Hz" button; rates tab reorganised with folded expert options; "Apply now" for the virtual pad type; optional automatic report on repeated stalls; expert option to read HID sources in a separate SDL thread (off by default); no allocation on the input thread for the UI snapshot; handled errors are logged.

## Nettoyage HidHide et résolution (0.10.6)

**FR** — Lors de l'activation, ProInput retire de la liste des applications autorisées de HidHide les anciennes copies de lui-même (ProInput.exe ou RLInputLab.exe à un autre emplacement). Les autres applications ne sont jamais touchées ; la sauvegarde « before-… » garde la liste d'origine. Un profil enregistré en 13 à 16 bits est chargé en résolution native.

**EN** — On activation ProInput removes older copies of itself (ProInput.exe or RLInputLab.exe at another path) from HidHide's allowed applications. Other applications are never touched; the "before-…" backup keeps the original list. A profile saved at 13 to 16 bits loads at native resolution.

## Charge processeur (0.10.5)

**FR** — (1) La boucle ne recalcule plus rien tant que l'état de la manette et le profil ne changent pas. (2) Un avertissement apparaît dans l'onglet cadence quand la lecture est à 4000 Hz ou plus (un cœur occupé en permanence) et, avec la sortie Automatique, quand jusqu'à 8000 états par seconde partent vers le pilote de la manette virtuelle (WUDFHost). (3) Option avancée **Cœur préféré pour la boucle d'entrée** (désactivée par défaut) : indique à Windows un cœur de performance qui n'est pas le cœur 0, sans verrouillage ; le résultat figure dans le rapport (« Preferred core »). (4) Correction : un doigt qui bouge sur le pavé tactile est maintenant envoyé même si les sticks et les boutons ne changent pas (sortie Automatique).

**EN** — (1) The loop no longer recomputes anything while the pad state and the profile are unchanged. (2) A warning appears on the rates tab when reading at 4000 Hz or more (one core kept busy) and, with automatic output, when up to 8000 states per second go to the virtual pad's driver (WUDFHost). (3) Advanced option **Preferred core for the input loop** (off by default): a hint to Windows for a performance core that is not core 0, not a lock; the result appears in the report ("Preferred core"). (4) Fix: a finger moving on the touchpad is now sent even when sticks and buttons do not change (automatic output).

## Rapport de diagnostic : section « Loop and system » (0.10.3)

**FR** — Le rapport mesure pendant 1 s : la part de cœur utilisée par la boucle d'entrée (temps utilisateur et noyau), la priorité réellement appliquée (classe du processus et du thread), la cadence de lecture, le plan d'alimentation et les processus les plus actifs. Elle sert à comparer deux machines.

**EN** — The report samples for 1 s: how much of a core the input loop uses (user and kernel time), the priority actually applied, the loop rate, the power plan and the busiest processes. Meant for comparing two machines.

## Fréquence de lecture par défaut / Default read rate (0.10.2)

**FR** — La lecture est à 1000 Hz par défaut (boucle à 2000 tours/s) : presque aucune manette n'envoie plus, et 8000 Hz garde un cœur à 100 %. Après « Tester la fréquence de la manette », un bouton propose la fréquence de lecture adaptée à la pointe mesurée. Les profils déjà enregistrés gardent leur valeur.

**EN** — Reading defaults to 1000 Hz (a 2000 Hz loop): almost no pad sends more, and 8000 Hz keeps a core at 100 %. After "Test the pad's rate", a button offers the read rate that fits the measured peak. Saved profiles keep their value.

## Manette virtuelle PlayStation, palettes et pavé tactile / PlayStation virtual pad, paddles, touchpad (0.10.0)

**FR** — Réglages → *Manette virtuelle* : Xbox 360 (par défaut, compatible partout), DualShock 4 ou DualSense. Avec une manette PlayStation virtuelle, les jeux qui la gèrent (Rocket League) affichent les boutons PlayStation. Points à connaître :
- Une manette PlayStation n'est pas vue par les jeux uniquement XInput.
- Désactivez Steam Input pour le jeu (Steam → Propriétés → Manette), sinon Steam la retransforme en manette Xbox.
- Le changement s'applique à la prochaine activation de la manette virtuelle.
- Le pavé tactile (un ou deux doigts + clic) est transmis aux manettes PlayStation virtuelles. Le gyroscope, les gâchettes adaptatives et la barre lumineuse ne sont pas transmis.
- *Palettes, touches Fn et pavé tactile* : chaque palette arrière / touche Fn de la DualSense Edge et le clic du pavé tactile peuvent être envoyés vers un bouton habituel (A, B, LB…). Sans réglage, seul le clic du pavé tactile passe (manette PlayStation virtuelle).
- La vibration demandée par le jeu est transmise à la manette réelle.

**EN** — Settings → *Virtual controller*: Xbox 360 (default, works everywhere), DualShock 4 or DualSense. Games that support PlayStation pads (Rocket League) then show PlayStation prompts. Games that only speak XInput will not see a PlayStation pad; turn Steam Input off for the game; the change applies at the next activation. Touchpad (one or two fingers + click) is forwarded; gyro, adaptive triggers and lightbar are not. DualSense Edge paddles / Fn keys and the touchpad click can each be mapped to a usual button.

## Diagnostic des ralentissements / Stall diagnosis (0.9.6)
- Le journal et le rapport indiquent maintenant dans quel appel la boucle d'entrée a perdu du temps : mise à jour SDL des manettes, envoi vers la manette virtuelle, appel de vibration, commande de l'interface, GC, ou autre. / The log and report now name the call that stalled the input loop.

## Forme de la course / Travel shape (0.9.5)
- Avancé → « Forme de la course » : Cercle, Carré (étirement constant) ou **Carré progressif** (cartographie FG-squircular de Fong, 2014, forme radiale) : l'angle de la poussée est conservé, haut/bas/gauche/droite ne sont jamais modifiés, et l'étirement croît avec l'intensité (diagonale : ×1,005 à 20 %, ×1,035 à 50 %, ×1,18 à 90 %, ×1,41 à 100 %). « Native » n'est plus dans cette liste : préréglage « Native ». Les profils de la 0.9.2 (nom « EllipticalSquare ») se chargent et utilisent la même transformation. / Progressive square keeps every angle; Native travel is the "Native" shape preset.

## Interface (0.9)
- Accueil : assistant de premier lancement (relançable depuis Accueil ou Paramètres), puis tableau de bord de l'état réel (source, moteur, vérification, profil, fréquences). « Actif et vérifié » n'apparaît que si la vérification a réussi. / Home: first-launch assistant, then a dashboard of the real state.
- Mode simple / avancé (Paramètres ou haut de la page Réglages) : les réglages masqués gardent leurs valeurs. / Simple and advanced modes: hidden settings keep their values.
- Chaque curseur a une case de saisie (virgule ou point, Entrée pour valider).
- Diagnostic → rapport : aperçu avant enregistrement ; anonymisé par défaut, détaillé et profil sur demande.
