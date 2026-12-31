# ProInput

**FR** — Logiciel Windows libre pour régler finement une manette (zones mortes, courbes, résolution, calibration, fréquences jusqu'à 8000 Hz) et la présenter aux jeux comme une manette virtuelle, en masquant la vraie pour éviter les doubles entrées. Conçu pour Rocket League, utilisable avec tout jeu compatible manette.

**EN** — Free Windows tool to fine-tune a gamepad (dead zones, curves, resolution, calibration, rates up to 8000 Hz) and present it to games as a virtual pad, hiding the real one to avoid double input. Built with Rocket League in mind, works with any game that supports a controller.

> **Version bêta / Beta.** Testée par une petite communauté sur quelques manettes. Les retours sont bienvenus (voir *Signaler un problème*). / Tested by a small community on a few pads. Feedback welcome (see *Reporting a problem*).

## Fonctions / Features

- **Zones mortes** intérieure (radiale ou axiale) et extérieure, anti-zone morte, forme de la course (cercle, carré, hybride). / Inner (radial or axial) and outer dead zones, anti-dead zone, travel shape (circle, square, hybrid).
- **Courbes de réponse** (puissance, sinus, courbe libre à 5 points), gains par axe, gâchettes (zone morte, course, courbe). / Response curves (power, sine, free 5-point curve), per-axis gains, triggers.
- **Résolution** 6 à 12 bits ou native, **calibration** des sticks par manette (centre, contour circulaire, asymétrie). / 6 to 12-bit or native resolution, stick calibration for each controller (centre, circular outline, asymmetry).
- **Fréquences** de lecture jusqu'à 8000 Hz, sortie automatique ou fixe. / Read rate up to 8000 Hz, automatic or fixed output.
- **Tests de la manette** : polling rate, circularité, résolution et linéarité, bruit des sticks, latence ajoutée par ProInput. Résultats en image. / Controller tests: polling rate, circularity, resolution and linearity, stick noise, latency added by ProInput. Results saved as pictures.
- **Remappage** des boutons habituels et des gâchettes : un autre bouton, une touche du clavier, un bouton de souris, ou rien. Un appui reste un appui, sans répétition. / Remapping of the usual buttons and triggers: another button, a keyboard key, a mouse button, or nothing. One press stays one press, never repeated.
- **Overlay pour OBS** : la manette et les appuis en direct dans les vidéos et les streams. Visuels : Claude. / Overlay for OBS: the controller and what is pressed, live in videos and streams. Pictures: Claude.
- **Manette virtuelle** Xbox 360 (par défaut), DualShock 4 ou DualSense (expérimental), pavé tactile, palettes de la DualSense Edge réassignables. / Virtual Xbox 360 (default), DualShock 4 or DualSense (experimental), touchpad, remappable DualSense Edge paddles.
- **Masquage** automatique de la vraie manette avec HidHide, vérification de ce que voient les jeux, outil de récupération *ProInput Recovery*. / Automatic hiding with HidHide, check of what games see, *ProInput Recovery* tool.
- **Prise en main** : installation et réglage guidés, visite de chaque onglet, taille du texte réglable, palettes pour daltoniens. / Getting started: guided installation and tuning, tour of each tab, adjustable text size, colour-blind palettes.
- **Mises à jour** depuis ProInput : annonce des nouvelles versions, téléchargement vérifié (SHA-256) et installation en un clic. / Updates from within ProInput: new versions announced, verified download (SHA-256) and one-click installation.
- **Profils** : codes de partage, changement avec la manette, un profil par jeu. / Profiles: share codes, switching from the controller, one profile per game.
- **Test de santé des sticks** et filtres anti-tremblements et anti-rebond (désactivés par défaut). / Stick health test, anti-jitter and anti-rebound filters (off by default).
- Préréglages, mode simple ou avancé, interface en français et en anglais, rapport de diagnostic anonymisé. / Presets, simple or advanced mode, French and English UI, anonymised diagnostic report.

## Configuration requise / Requirements

- Windows 10 ou 11, 64 bits. Droits administrateur (demandés au lancement). / Windows 10 or 11, 64-bit. Administrator rights (asked at start).
- **HidHide** (installateur inclus) : pilote de masquage de Nefarius. Un redémarrage peut être demandé. / HidHide (installer included): Nefarius' hiding driver. A reboot may be asked.
- **HIDMaestro** : pilote de manette virtuelle, installé à la première activation avec un certificat auto-signé. Désinstallable depuis Diagnostic. / HIDMaestro: virtual pad driver, installed on first activation with a self-signed certificate. Removable from Diagnostics.

## Installation

1. Télécharger `ProInput-Setup-x.y.z.exe` dans les [Releases](../../releases). / Download it from the Releases.
2. Vérifier son empreinte SHA-256 avec `SHA256SUMS.txt` publié à côté (`certutil -hashfile ProInput-Setup-x.y.z.exe SHA256`). / Check its SHA-256 against the published `SHA256SUMS.txt`.
3. Lancer l'installateur. L'exécutable n'est pas signé : Windows SmartScreen peut afficher un avertissement (« Informations complémentaires » → « Exécuter quand même »). / The executable is not code-signed: SmartScreen may warn ("More info" → "Run anyway").

## Utilisation / Usage

1. Au premier lancement, l'assistant installe HIDMaestro et HidHide, puis aide à choisir la manette. / On first start a wizard installs HIDMaestro and HidHide, then helps to pick the pad.
2. Régler la manette (onglet Réglages), puis **Activer** : la manette virtuelle apparaît et la vraie est masquée. / Tune the pad, then **Activate**.
3. Diagnostic → « Vérifier la visibilité côté jeu » doit indiquer une seule manette. / Diagnostics → the visibility check must report a single pad.
4. Avec une manette virtuelle PlayStation, désactiver Steam Input pour le jeu. / With a PlayStation virtual pad, turn Steam Input off for the game.
5. En cas de problème, **ProInput Recovery** (menu Démarrer) rend la manette au système même si ProInput ne démarre plus. / If anything goes wrong, ProInput Recovery gives the pad back even if ProInput no longer starts.

Le détail des versions est dans [CHANGELOG.md](CHANGELOG.md). / Version history in CHANGELOG.md.

## Signaler un problème / Reporting a problem

Ouvrir une *issue* avec le rapport de diagnostic (Diagnostic → « Créer un rapport de support » ; il est anonymisé par défaut et prévisualisé avant l'enregistrement). / Open an issue with the diagnostic report (anonymised by default, previewed before saving).
Pour une faille de sécurité, utiliser plutôt l'onglet *Security* → *Report a vulnerability*. / For a security issue, use Security → Report a vulnerability instead.

## Compiler / Building

1. SDK .NET 10 (x64). / .NET 10 SDK (x64).
2. `build.cmd` lance les tests puis publie `dist\ProInput\ProInput.exe` (autonome). / runs the tests and publishes a self-contained build.
3. Installateur : Inno Setup 6, `ISCC installer\ProInput.iss`, puis `installer\sha256.cmd`. / Installer: Inno Setup 6.

Chaque envoi sur GitHub est compilé et testé sur Windows (`.github/workflows/build.yml`). Un tag `vX.Y.Z`, ou *Actions → Build → Run workflow* avec « release » coché, crée un brouillon de Release avec l'installateur et ses empreintes. Le numéro de version doit être identique dans `Infra.cs`, le `.csproj`, `ProInput.iss` et la première ligne de `CHANGELOG.md`. / Every push is built and tested on Windows; a `vX.Y.Z` tag, or Actions → Build → Run workflow with "release" ticked, creates a draft release.

## Bon à savoir / Good to know

- Les mesures de latence de ProInput sont son coût interne, pas la latence de bout en bout. / ProInput's latency figures are its internal cost, not end-to-end latency.
- ProInput ne se connecte à Internet que pour ses mises à jour : il demande à GitHub la liste des versions au démarrage puis toutes les 12 heures, sans envoyer de donnée personnelle ni de réglage. Désactivable dans Paramètres. / ProInput only goes online for its updates: it asks GitHub for the list of versions at start and every 12 hours, without sending personal data or settings. Can be turned off in Settings.
- HIDUSBF (overclocking USB) n'est pas fourni : ProInput lance seulement la copie téléchargée par l'utilisateur. / HIDUSBF is not included.

## Compétition et anti-triche / Competition and anti-cheat

> **FR** — ProInput ne contient ni macro, ni turbo, ni aucune automatisation d'entrée : il ne fait que transformer ce que vous faites avec votre manette (zones mortes, courbes, résolution, calibration, remappage d'un bouton vers une seule action). Il a été conçu pour respecter le règlement d'Epic Games pour Rocket League, mais il **n'est ni approuvé ni reconnu officiellement** par Epic Games ou Psyonix. Je ne peux donc pas garantir que son utilisation soit autorisée en compétition, ni qu'il ne sera pas interdit ou détecté par Easy Anti-Cheat si le règlement ou l'anti-triche évoluent. Vérifiez le règlement de chaque compétition ; vous utilisez ProInput sous votre propre responsabilité.
>
> **EN** — ProInput contains no macro, no turbo and no input automation of any kind: it only transforms what you do with your controller (dead zones, curves, resolution, calibration, one button remapped to one action). It was designed to follow Epic Games' rules for Rocket League, but it is **not officially approved or endorsed** by Epic Games or Psyonix. I therefore cannot guarantee that its use is allowed in competition, nor that it will not be banned or detected by Easy Anti-Cheat if the rules or the anti-cheat change. Check the rules of each competition; you use ProInput at your own risk.

## Licence / License

ProInput est un logiciel libre sous **GNU General Public License v3.0** : voir [LICENSE](LICENSE). Copyright (C) 2026 Damosgore.
Composants tiers redistribués sans modification, sous leur propre licence (textes complets dans [`licenses/`](licenses), installés avec le programme) :

| Composant / Component | Licence | Source |
|---|---|---|
| HidHide (installateur) | MIT — Eric Korff de Gidts, Benjamin Höglinger-Stelzer | https://github.com/nefarius/HidHide |
| HIDMaestro | MIT — HIDMaestro Contributors (inclut usbip-win2 BSD-2-Clause, DsHidMini BSD-3-Clause) | voir `licenses/` |
| SDL3 | zlib — Sam Lantinga | https://libsdl.org |
| .NET runtime, WPF, Windows Forms | MIT — .NET Foundation and Contributors | https://github.com/dotnet |

Empreintes des binaires tiers : `third_party/SHA256SUMS.txt`. / Third-party binary checksums.

## Marques / Trademarks

ProInput est un projet indépendant, sans lien avec Psyonix/Epic Games (Rocket League), Microsoft (Xbox, XInput, Windows), Sony Interactive Entertainment (PlayStation, DualShock, DualSense), Flydigi, GameSir, Nefarius Software Solutions ou le projet SDL, et n'est ni approuvé ni soutenu par eux. Les marques citées appartiennent à leurs propriétaires et ne servent qu'à décrire la compatibilité. Pour être reconnue par les jeux, la manette virtuelle reprend l'identité USB d'une manette Xbox 360, DualShock 4 ou DualSense ; elle n'est pas un produit de ces fabricants.

*ProInput is an independent project, not affiliated with, endorsed or sponsored by any of the companies above. Trademarks belong to their owners and are used only to describe compatibility.*
