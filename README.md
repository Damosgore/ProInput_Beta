# ProInput 0.12.0

**FR** — Logiciel Windows pour personnaliser une manette (zones mortes, courbes, résolution 6–12 bits ou native, gains, calibration, cadence de sortie) et l'envoyer aux jeux comme une manette Xbox 360 virtuelle, en masquant la manette réelle (HidHide) pour éviter le double input.
**EN** — Windows tool to customize a gamepad (dead zones, curves, 6–12 bit or native resolution, gains, calibration, output rate) and expose it to games as a virtual Xbox 360 pad, hiding the real one (HidHide) to avoid double input.

## Compiler / Build
1. Installer le SDK .NET 10 (x64) / install the .NET 10 SDK.
2. Double-cliquer `build.cmd` (lance les tests puis publie `dist\ProInput\ProInput.exe`, autonome).
3. Pour un installateur : `ISCC installer\ProInput.iss`, puis `installer\sha256.cmd` écrit `dist\SHA256SUMS.txt` (à publier avec le fichier).
3. Optionnel : Inno Setup 6 → `ISCC installer\ProInput.iss`.
4. En cas d'échec, envoyer `build.log`.

## Utilisation / Usage
1. Lancer en administrateur (demandé automatiquement). Onglet Accueil : installer HidHide (inclus) si besoin.
2. Choisir la manette en haut, régler/calibrer, cliquer **Activer**. Le premier lancement installe le pilote HIDMaestro.
3. Diagnostic → « Vérifier la visibilité côté jeu » : doit afficher une seule manette. Sinon « Corriger automatiquement ».
4. Redémarrage de Windows possible après installation de HidHide.

## Fréquences / Rates
- Lecture et sortie jusqu'à 8000 Hz. « Tester la fréquence de la manette » mesure ce que la manette envoie réellement. En XInput beaucoup de manettes restent à 1000 Hz ou moins, mais ce n'est pas une limite de XInput (une G7 Pro 8K y atteint 8000 Hz) : mesurez, et si le résultat est bas essayez le mode HID/D-input.
- Overclocking USB : HIDUSBF n'est **pas fourni** (aucune licence de redistribution). Réglages → section « Overclocking USB » : pointez le dossier décompressé, lancez-le depuis le logiciel.

- Mode de performance de la boucle (Équilibré / Performance / Expert) et option « boutons sans attente » : page Fréquences. / Loop performance mode and "buttons without waiting" option: Rates page.

## Interface (0.9)
- Accueil : assistant de premier lancement (relançable depuis Accueil ou Paramètres), puis tableau de bord de l'état réel (source, moteur, vérification, profil, fréquences). « Actif et vérifié » n'apparaît que si la vérification a réussi. / Home: first-launch assistant, then a dashboard of the real state.
- Mode simple / avancé (Paramètres ou haut de la page Réglages) : les réglages masqués gardent leurs valeurs. / Simple and advanced modes: hidden settings keep their values.
- Chaque curseur a une case de saisie (virgule ou point, Entrée pour valider).
- Diagnostic → rapport : aperçu avant enregistrement ; anonymisé par défaut, détaillé et profil sur demande.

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

## Développement : Git et compilation automatique / Development: Git and CI

**FR** — Le projet est un dépôt Git. À chaque envoi (`git push`) sur GitHub, `.github/workflows/build.yml` compile ProInput sur une machine Windows : vérification que le numéro de version est le même partout, tests, publication, installateur Inno Setup et sommes SHA-256. Une croix rouge sur GitHub = la version ne compile pas, ne pas la distribuer ; l'installateur de chaque compilation réussie est dans *Actions → la compilation → Artifacts* (30 jours). Pour une version : mettre le même numéro dans `Infra.cs`, le `.csproj`, `ProInput.iss` et la 1re ligne du README, puis `git tag v0.11.0` et `git push --tags` : un brouillon de « Release » est créé avec l'installateur.

**EN** — The project is a Git repository. Every push to GitHub runs `.github/workflows/build.yml` on Windows: version-number check, tests, publish, Inno Setup installer and SHA-256 sums. A red cross means it does not build; each successful run keeps the installer under *Actions → run → Artifacts* (30 days). For a release: same number in `Infra.cs`, the `.csproj`, `ProInput.iss` and README line 1, then `git tag v0.11.0` and `git push --tags`: a draft release with the installer is created.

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

## Annuler / Undo
**ProInput Recovery** (menu Démarrer, ou Diagnostic → « ProInput Recovery… », ou `ProInput.exe --recovery`) : inspecte sans rien modifier puis restaure uniquement ce que ProInput avait enregistré (entrées HidHide ajoutées, réglages d'alimentation), même si ProInput ne démarre plus. Les entrées HidHide d'autres programmes ne sont jamais touchées ; aucun pilote ni périphérique n'est supprimé. / Inspects without changing anything, then restores only what ProInput recorded; works even if ProInput no longer starts.

Arrêter la sortie rétablit HidHide (seuls les changements faits par le logiciel sont annulés). Diagnostic → « Annuler tous les changements HidHide ». Le pilote virtuel se retire via Diagnostic → Désinstaller.

## Limites connues / Known limits
- Interface WPF et intégration HidHide/HIDMaestro non testées sur matériel réel dans cette version : retours bienvenus (rapport de support dans Diagnostic).
- Manettes : Flydigi Vader 5 Pro visée en priorité ; Xbox/PlayStation/Switch/autres via SDL3 (non testées).
- Les mesures sont le coût interne, pas la latence de bout en bout. HIDUSBF non inclus.

## Licences / Licenses
MIT (HidHide, HIDMaestro), zlib (SDL3) : voir `licenses\`. Vérifier le sha256 dans `third_party\SHA256SUMS.txt`.
