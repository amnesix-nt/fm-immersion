# Archivix Bridge — plugin FM27

Plugin **BepInEx 6 (Unity IL2CPP)** pour Football Manager 27, en **lecture seule** : il lit l'effectif, la tactique,
le club et le prochain match via le système de bindings de l'interface du jeu, puis écrit
`archivix-snapshot.json` (format `archivix/1`) que le module `fm` de FM Immersion importe.

- Jamais d'écriture dans la mémoire du jeu ni dans les sauvegardes. Une seule action de jeu depuis 0.7.0, sur clic du
  joueur dans FM Immersion : poser la semaine d'entraînement d'équipe (voir plus bas, réglage `PoserEntrainement`).
- Un instantané au chargement d'une partie, puis à chaque nouveau jour de jeu (au plus tard toutes les 60 s).
- `archivix-status.json` (date de jeu et club) suit le jeu toutes les 10 s depuis 0.5.3 : un instantané complet prend
  1 à 2 minutes et garde la date de son début, FM Immersion affiche donc la date de ce fichier quand elle est plus récente.
- Écriture atomique (`.tmp` puis renommage) ; jamais d'instantané vide.

## Fichiers

| Fichier | Rôle |
|---|---|
| `src/Plugin.cs` | Point d'entrée BepInEx, boucle d'instantanés, serveur local facultatif `http://localhost:8727` (sonde, coupé par défaut) |
| `src/FmBindingReader.cs` | Lecture groupée des bindings (chemins texte, ex. `game.GameCurrentManagerClubTeam/Club/Squad`) |
| `src/PressWindow.cs` | Conférence de presse FM Immersion affichée par-dessus FM27 (UI Toolkit), réponses écrites pour l'appli |
| `src/TodayWindow.cs` | Écrans FM Immersion (F7) : onglets Aujourd'hui, Gazette, Dépêches, Avant-match, préparés par l'appli |
| `src/Skin.cs` | Fondations du skin « La Marge » (`SkinEnJeu`) : interrupteur F9 qui retire tout ce que le plugin pose dans les écrans du jeu, mesure du coût par image (`SkinMesure`), visages lus hors du thread du jeu avec cache borné |
| `src/SkinSurvey.cs` | Outil d'étude (`SkinReleves`) : relevé en lecture seule de la structure des écrans de FM27 |
| `src/Feuille.cs` | Skin « Feuille de match » : couleurs et blocs communs de nos écrans en jeu (F7, conférence) |
| `src/Probe.cs` | Sonde de découverte (`/api/probe`, `/api/properties`, `/api/refprops`) et file du thread principal |
| `config/chemins.json` | **Données supplémentaires sans recompiler** : chemins lus à chaque instantané (bloc `custom`) |

## Réglage

`BepInEx\config\fr.archivix.bridge.cfg`, clé `Dossier` : dossier où écrire les instantanés.
Par défaut `Documents\Sports Interactive\Football Manager 27\archivix`. FM Immersion le renseigne à l'installation.

Autres clés : `LireTactique` (non par défaut), `LireEfficacite` (oui par défaut depuis 0.5.5),
`LireCompo` (non par défaut, expérimental : joueur à chaque poste), `LireJoueursEtendus` (non par défaut, expérimental : moral, hiérarchie, étoiles du staff), `LireCibles` (non par défaut, expérimental : cibles du mercato), `Decouverte` (oui par défaut : rapport
`archivix\config\decouverte.json`), `ServeurLocal` (non par défaut depuis 0.4.5 : serveur `http://localhost:8727`, sans
en-tête CORS, inutile pour FM Immersion ; un port déjà pris n'empêche plus le plugin de démarrer), `RelectureSecondes` (300 par défaut, 60 au minimum : relecture complète même sans
changement de date).

## Match en direct (0.5.0)

Clé `LireMatchDirect` (oui par défaut). Toutes les 20 s, le plugin demande au jeu si un match est en cours
(`IsDuringMatch`) ; pendant le match, il relit toutes les 15 s le match du manager
(`GameCurrentManager/LatestScoresHumanFixtures/#0`) et écrit `archivix-live.json` (format `archivix-live/1`) :
`home`, `away`, `homeScore`, `awayScore`, `result`, `minute` (« 19 min. », « FDM » à la fin), `final`, `scorers`
(texte du jeu), `homeEvents`/`awayEvents` (`type` 0 but, 2 penalty ; `time`), `gameDate`, `inMatch`, `updatedAt`.
Le fichier garde le dernier état jusqu'au match suivant. FM Immersion s'en sert pour le direct Discord.
Chemins validés en jeu le 07/11/2026 (sonde Carnet, 66 relevés sans gêne) ; remplacements et statistiques ne sont pas
exposés par cette liste.

**Rapport de match (0.5.4)** : à la fin du match (dernière lecture, ou `HasFinalResult`), le relevé est complété depuis
`GameCurrentManagerClubTeam/LastFixture`, le seul endroit où le jeu renseigne le détail (sonde Carnet du 08/11/2026 :
pendant le match, `HomeLineup`/`AwayLineup` du match en cours sont vides et le passeur n'est pas encore écrit) :
`homeEvents`/`awayEvents` reprennent `HomeEventInfosLong`/`AwayEventInfosLong` avec `player` (buteur) et `assist`
(passeur, `Player2`, null sans passe décisive) ; `homeLineup`/`awayLineup` listent `{name, rating, events}` par joueur
(`PlayerEvents` du jeu, laissés bruts : leur type n'est pas encore connu, les cartons devraient y être). Même match
vérifié par les noms des équipes. FM Immersion en tire les passeurs décisifs du résumé final sur Discord.
Penalty : le jeu préfixe la minute du buteur (« pen 36' », événement de type 2) ; un penalty manqué n'apparaît pas.

**0.5.6** : pendant le match, chaque événement reçoit `player` (`HomeEventInfos/#n/Player/Name`, null si le jeu ne le
donne pas). Type 3 = expulsion (vu en jeu le 08/11/2026 : « expulsé 74' ») ; les cartons jaunes ne sont pas dans cette
liste. Le rapport de match, absent du relevé final quand `LastFixture` désigne encore le match précédent au coup de
sifflet, est retenté toutes les 15 s pendant 3 minutes, et le relevé réécrit dès qu'il est lu.

**0.5.7** : lecture incomplète. Le 09/11/2026, cinq instantanés de suite ont perdu toutes les stats des joueurs et
les consignes de la tactique (bloc `custom`) : les 4 500 requêtes de `chemins.json` partent dans la même frame, et en 8 s
le jeu n'avait rendu que les réponses immédiates. Désormais, à chaque niveau, on attend tant que des réponses arrivent
(jusqu'à trois fois le délai), puis les requêtes restées sans réponse (20 ou plus) repartent par paquets de 300.
`collecte.chemins` donne le compte (« lue : 3 950/4 470 valeurs, … récupérées par paquets ») et le journal BepInEx un
avertissement. Une lecture restée incomplète (aucune valeur pour les joueurs, ou section `tactique` vide) est refaite une
minute plus tard, trois fois au plus par jour de jeu, et ne remplace jamais une lecture complète du même jour.

**0.5.8** : relecture du 10/11/2026 (journal BepInEx et instantanés d'une partie en cours). Pendant un match, un paquet
entier de 300 requêtes restait parfois sans réponse : trois ou quatre joueurs sans aucune stat dans un instantané
pourtant marqué « lue ». Un paquet resté entièrement muet est maintenant renvoyé une fois avec un délai double, et un
seul joueur sans aucune valeur suffit à marquer la lecture incomplète (donc à la refaire une minute plus tard).
Direct : une réponse manquée à « un match est-il en cours ? » ne déclare plus le match fini (état gardé, quatre lectures
au plus). Montants : l'affichage anglais du jeu (« €1.2K p/w », « €1,250 ») et les milliards (« Md », « B ») sont lus
correctement ; avant, un salaire affiché en anglais valait 1 €. `chemins.json` de cette version contient la lecture de la
boîte de réception du coach (clés `boite00…29`, FM Immersion 0.1.129). Plus de lecture complète pendant un match
(le jeu ramait) : elle part dès le coup de sifflet final, le direct continue.

**0.5.9** : fluidité. Les requêtes d'une lecture partaient toutes dans la même image du jeu (plus de 5 000 pour
`chemins.json`), d'où un à-coup à chaque jour de jeu. Le plugin ne prend plus que 3 ms par image au thread du jeu et
envoie ses requêtes par tranches de 50 ; le reste attend l'image suivante. `collecte.duree` et le journal BepInEx donnent
la durée de chaque lecture et le temps pris au thread du jeu (total, et pire image). Quatre lectures qui ne répondaient
jamais sont retirées de `chemins.json` (`pretEntrant`, `equipeTypeBrut`, `equipeContexte`, `resultatsImposes`).

**0.6.1** : partie commencée sans emploi. Au début d'une partie sans club, le jeu renvoie une équipe vide (sans nom ni
joueurs) : le plugin la prenait pour un club, attendait un effectif qui ne venait pas et n'écrivait ni instantané ni
`archivix-status.json`. FM Immersion restait sur l'ancienne sauvegarde. Une équipe sans nom compte maintenant comme
« sans club » (état écrit avec `club: null`).

## Garde-fou « écran Tactique » (0.3.0)

Toute lecture liée à la tactique (`LireTactique`, `LireEfficacite`, `LireCompo`, section `tactique` de `chemins.json`,
sondes `/api/probe` et `/api/squad`) est **sautée tant que l'écran Tactique de FM27 est ouvert**, ou si son état est
inconnu. L'état est lu dans le fil d'événements de l'interface que le jeu tient pour son rapporteur de plantage
(`LocalLow\Sports Interactive\Football Manager 27\backtrace\bt-breadcrumbs-*`, événements `Panel Opened/Closed` de
`TacticalPlannerTool` du lancement en cours) : aucune requête au jeu. L'instantané indique ce qui a été lu ou sauté
dans `collecte` (ex. `{"tactique": "sautée : écran Tactique ouvert"}`).

## Propriétés « de contexte »

Syntaxe de chemin `Propriete{Contexte=valeur,Autre=valeur}`, utilisable aussi dans `chemins.json`. Une valeur est un
nombre, `true`/`false`, ou une référence : `@team` (équipe du club humain), `@human` (manager humain), `@person`
(joueur courant, section `joueur`). Exemples :
`"joueurPoste3": "PlayerFromTeamSelectionIndex{TeamSelectionIndex=3}/Name"` (section `tactique`),
`"moral": "Morale{team=@team,human=@human}"` (section `joueur`).
Le rapport `decouverte.json` liste, pour les principaux types de référence, chaque propriété et les contextes qu'elle
exige (`null` = aucun), ainsi que tous les noms de contexte connus du jeu. Il est écrit une fois par lancement, à partir
des tables statiques de l'interface (aucune requête au jeu).

## Instantané : blocs ajoutés en 0.3.0

- `lineup` (si `LireCompo`, 0.3.1) : `[{ "index": 0-10, "playerId", "playerName", "positionIP", "positionOOP",
  "ipRole", "oopRole", "roleOverride", "personalisedIP", "personalisedOOP" }]` ; codes de poste et de rôle :
  masques `PositionMask`, `InPossessionRole`, `OutOfPossessionRole` (voir `codes-roles-tactique.json`). `null` si le jeu
  ne répond pas.
- `playersExtended` (si `LireJoueursEtendus`, 0.3.1) : par id de joueur `{ morale, moraleText, happinessClub,
  happinessManagement, happinessPlayingTime, happinessTraining, hierarchy, currentStars, potentialStars, personality,
  mediaHandling, currentAbility, potentialAbility }` (champs absents si le jeu ne répond pas).
- Efficacité tactique (si `LireEfficacite`) : désormais lue avec son contexte `{human}`.
- 0.5.5 : la tactique (bloc `tactic`, section `tactique` de `chemins.json`, efficacité) est celle que renvoie l'équipe,
  `GameCurrentManagerClubTeam/Tactic{Boolean=true}`. La référence construite à la main tombait sur un « 4-4-2 » par
  défaut, sans efficacité ; avec la bonne, le jeu répond (08/11/2026 : « 4-1-5 MD 2MO… », efficacité 43 %).
- `collecte` : `{ "tactique" | "efficacite" | "compo": "lue" | "désactivée (réglage)" | "sautée : …" | "erreur : …" }`.

## Cibles du mercato (0.4.0, réglage `LireCibles`)

Joueurs d'autres clubs que le joueur suit, pour la page « Cibles du mercato » de FM Immersion. Sources (propriétés trouvées
dans `decouverte.json`, remplaçables sans recompiler par la section `cibles` de `chemins.json`) :

- `selection` : `GameCurrentManager/HumanPersonSearch{team=@team,Type=0}/PersonList` (joueurs de la sélection, Recrutement > Sélections). **Le jeu ne remplit cette liste que pendant que l'écran Sélections est affiché** : ailleurs elle revient vide, et le plugin garde alors la dernière liste lue (0.4.3). `HumanSelectedShortlist` ne donne que la fiche de la sélection (nom, nombre) ;
- `cibles` : `GameCurrentManagerClubTeam/Club/PlayerTargetsList{human=@human}` (cibles du recrutement).

Une source peut renvoyer une liste de joueurs, une liste de fiches qui contiennent un joueur, ou une fiche qui contient
la liste : le plugin garde les joueurs (40 au plus, par paquets de 10). Pour chacun : les champs de `players`
(attributs en fourchette selon la connaissance du recrutement), plus `club`, `sources` et `scout` (étoiles du staff et
des recruteurs, connaissance, recommandation, meilleur poste et rôles vus par le recrutement, fourchettes de valeur et de
salaire, clubs intéressés, statut de transfert, personnalité). Écrit dans le bloc `shortlist` de l'instantané ; relu à
chaque nouveau jour de jeu, ou dès que le nombre de joueurs d'une liste change (0.4.1). `targetSources` indique, par source, le nombre de joueurs trouvés et, si aucun,
la forme de la réponse du jeu (pour corriger le chemin). Aucune lecture liée à la tactique.

## État courant (0.4.2)

À chaque instantané, le plugin écrit aussi `archivix-status.json` dans son dossier :
`{"schema":"archivix-status/1","gameDate":"yyyy-MM-dd","club":"Nom"}`. Les valeurs viennent de l'instantané, sans lecture
de plus. FM Immersion s'en sert pour savoir quelle partie est chargée et si le manager a un club.
Sans équipe chargée depuis 45 s (manager sans club), le plugin lit seulement `game.CurrentGameDate`, une fois par
minute au plus, et écrit le même fichier avec `"club": null`. La date du menu (1900-01-01) est ignorée.

## Requêtes au jeu : règles

- **Pas de lecture pendant un chargement (0.4.2).** Après le chargement d'une partie, le plugin attend 45 s de partie
  chargée sans interruption avant le premier instantané, et il vérifie entre chaque bloc de lecture que la partie est
  toujours chargée, avec le même club. Sinon il abandonne l'instantané. Depuis 0.4.6, un jour qui passe pendant la
  lecture ne l'arrête plus (avant, rien n'était écrit tant que le joueur avançait dans le calendrier). Un contexte vide (`@team` non résolu) n'est jamais
  envoyé au jeu. Cela fait suite au plantage du 01/11 à 18h02 : une lecture avait démarré 2 s après un chargement, puis
  le joueur avait quitté la partie.
- Chaque requête de binding est **désinscrite** dès sa réponse, même tardive, et **au délai dépassé** (0.2.2).
  Avant, une requête sans réponse restait active dans le jeu et s'ajoutait à chaque instantané : cause probable des gels
  de l'écran Tactique du 31/10 (FM27 figé ou arrêté pendant que des lectures de la tactique attendaient).
- Certaines propriétés sont « de contexte » : le jeu ne les résout que si la requête fournit un contexte
  (`BindingUtils.BuildRequest(...).AddContext(nom, valeur).BindOneShot(propriété, …)` ;
  `BindingUtils.RequiresContext(référence, propriété)` permet de le savoir). Sans contexte, elles ne répondent jamais.
  C'est le cas des pistes pour la compo (joueur par poste, rôles « Personnalisée ») : `PlayerFromTeamSelectionIndex`,
  `PositionFromTeamSelectionIndex`, `PlayerTeamSelectionIndex`, `TeamSelection`… À tester avec un contexte d'index de
  sélection, jamais pendant que l'écran Tactique est ouvert.

## Mises à jour

1. **Données à lire** : modifier `config/chemins.json`. FM Immersion le redéploie avec le plugin ; le plugin le relit à chaque
   instantané (pas de recompilation, pas de redémarrage du jeu).
2. **Code du plugin** : le plugin se compile contre les DLL d'interop générées par BepInEx dans le dossier du jeu.
   Elles appartiennent à l'éditeur : elles ne sont **ni versionnées ni publiées**, et la CI ne peut pas compiler le plugin.
   Il n'est donc **pas embarqué dans l'installeur FM Immersion** (construit par la CI, sans composant propriétaire,
   condition de la signature SignPath). Il est publié à part :

   ```powershell
   # version identique dans ArchivixBridge.csproj (<Version>) et Plugin.Version
   .\publier.ps1 -FMDir "G:\Steam\steamapps\common\Football Manager 27"
   ```

   Le script compile en local, calcule les empreintes SHA-256 et crée la release `fm-bridge-vX.Y.Z`
   (`ArchivixBridge.dll`, `chemins.json`, `fm-bridge.json`) **sans la marquer « latest »** : ce statut reste à la
   release de l'appli, que `tauri-plugin-updater` lit.
3. **Côté joueur** : carte « Plugin FM27 » dans une partie Football Manager. FM Immersion compare la version installée
   à la dernière release, télécharge, vérifie les empreintes, puis installe — seulement sur demande et jeu fermé
   (`src-tauri/src/fm_bridge.rs`).

## Prérequis côté joueur

BepInEx 6 « bleeding edge » pour Unity IL2CPP win-x64 dézippé à côté de `fm.exe`, puis un premier lancement du jeu
pour générer `BepInEx\interop`. FM Immersion n'installe pas BepInEx lui-même.

## Compiler en local

```powershell
dotnet build -c Release -p:FMDir="G:\Steam\steamapps\common\Football Manager 27"
```

`FMDir` peut aussi venir de la variable d'environnement `FM27_DIR`.

## Compiler sans le jeu (CI)

```bash
dotnet build -c Release -p:Stubs=true
```

GitHub compile le plugin à chaque PR de cette façon (job `plugin` de `.github/workflows/ci.yml`) et garde
`ArchivixBridge.dll` en artefact. BepInEx et Il2CppInterop viennent de NuGet (logiciels libres,
`nuget.bepinex.dev`, même version que chez le joueur : BepInEx 6.0.0-be.791, Il2CppInterop 1.5.3). Les DLL
d'interop du jeu, elles, sont remplacées par des **modèles de compilation** écrits pour le dépôt (`stubs/`) :
seulement les noms et signatures des types et membres que le plugin appelle, sans aucun code du jeu (chaque corps
lève une exception). En jeu, ce sont toujours les vraies DLL générées par BepInEx qui sont chargées.

- Vérifié le 10/11/2026 : compilé avec les modèles ou avec les vraies DLL du jeu, le plugin 0.5.9 référence
  exactement les mêmes types, membres et assemblages (DLL de même taille, seuls l'identifiant de module et les
  dates diffèrent).
- Si le plugin appelle un nouveau membre du jeu, la compilation sans le jeu échoue : ajouter sa signature au
  modèle de l'assemblage concerné, en la recopiant de la vraie DLL d'interop (même nom, mêmes types de paramètres
  et de retour, même `static`/`virtual`/`new`), puis compiler les deux façons.
- Les modèles ne sont **jamais** livrés : seule `ArchivixBridge.dll` part en artefact ou en release.
- La publication (`publier.ps1`) et le test en jeu restent sur le PC du joueur, avec les vraies DLL. La cartographie des données du jeu
(chemins, types, limites connues) est décrite dans le rapport `cartographie.md` produit pendant le développement.

## Centre de données (chemins.json, 01/11/2026, complété le 03/11/2026)

Toutes les statistiques de match de la saison de chaque joueur (écran Centre de données, toutes compétitions :
temps de jeu, victoires et points, xG, tirs, passes, centres, occasions, ballons perdus et récupérés, pressings,
tacles, interceptions, duels aériens, distance, gardien, fautes et cartons) sont lues par les clés `stat_<Propriété>`
de la section `joueur` de `config/chemins.json` (70 propriétés de `PersonReference` sans contexte, relevées dans
`decouverte.json`), en profond (`{ PropertyValue, Count }`). Surtout des totaux : FM Immersion en déduit les valeurs par 90
et les pourcentages. Aucune recompilation ; aucune lecture liée à la tactique. Import : `modules/fm/src/stats.ts`,
page Effectif > Centre de données.

**0.6.2** : conférence de presse dans le jeu. FM Immersion dépose la conférence du moment dans
`<Dossier>\fmimmersion-presse.json` (format `fmi-presse/1` : `key`, `title`, `subtitle`, `questions[{id, by, text,
answers[{tone, label, text}]}]`, `ui` ; tous les textes déjà rédigés dans la langue du joueur) et le retire quand il n'y a
plus de conférence. Le plugin le relit toutes les 5 s sur un thread à part ; une nouvelle conférence ouvre la fenêtre
(jamais pendant un match), F8 l'ouvre ou la ferme. Une question à la fois : trois réponses proposées, texte libre,
« Question suivante », « Pas de commentaire » (refus de toute la conférence), « Plus tard ». Les réponses vont dans
`<Dossier>\fmimmersion-presse-reponse.json` (`fmi-presse-reponse/1` : `key`, `declined`, `answers[{question, tone, text}]`,
écriture atomique), que FM Immersion enregistre pour la gazette et Discord. La fenêtre n'envoie rien au jeu : aucun effet
sur le moral ni la réputation. Clé `ConferenceEnJeu` (oui par défaut) pour la couper.
Affichage : FM27 n'a plus IMGUI (`OnGUI` lève « Method unstripping failed », test du 11/11/2026) ; la fenêtre est faite en
UI Toolkit, dans un panneau à nous (réglages copiés du panneau FM le plus haut, ordre +100) avec une police SDF du jeu
(sans police, aucun texte ne s'affiche). Validé en jeu le 11/11/2026 avec un plugin de test.

**0.6.3** : match plus fluide. Une lecture complète lancée juste avant le coup d'envoi continuait pendant le match
(journal du 13/11/2026 : lecture de 63 s pendant le match, 9,5 s prises au thread du jeu, images jusqu'à 108 ms ; « le
match 3D rame »). Le direct tient maintenant l'état « match en cours » (`Plugin.InMatch`), regardé toutes les 5 s pendant
une lecture complète ; dès qu'un match commence, la lecture s'arrête (tranches déjà en file comprises) et repart après
le coup de sifflet final. Le direct et les petites questions (date, match en cours ?) ne sont pas concernés.

**0.6.4** : compo et tactique presque en direct. La lecture complète ne repart qu'à chaque nouveau jour de jeu (ou toutes
les `RelectureSecondes`), si bien qu'un changement de onze ou de tactique dans FM27 mettait plusieurs minutes à arriver
dans FM Immersion. `SelectionLoop` relit toutes les 10 s les 11 lignes de la compo et le nom de la tactique active
(une centaine de petites requêtes, par tranches comme le reste) ; si l'un des deux a changé, la tactique est relue et
`archivix-snapshot.json` (et le fichier daté) réécrit avec la nouvelle compo, le reste de l'instantané gardé tel quel
(`collecte.compoRapide` donne l'heure). Jamais pendant un match, une lecture complète, ou tant que l'écran Tactique est
ouvert : le changement arrive une dizaine de secondes après avoir quitté cet écran. Les consignes d'équipe lues par
`chemins.json` attendent toujours la lecture complète.

**0.6.5** : panneau « Aujourd'hui » (preuve de concept, première étape de FM Immersion dans le jeu). FM Immersion écrit
`fmimmersion-aujourdhui.json` (format `fmi-aujourdhui/1` : briefing de l'adjoint, une de la dernière gazette, textes déjà
rédigés) dans le dossier du plugin ; le plugin le relit toutes les 5 s et l'affiche à droite de l'écran, par-dessus le jeu,
quand le joueur appuie sur **F7** (jamais d'ouverture automatique). Même technique que la conférence (panneau UI Toolkit à
nous, ordre juste sous la conférence), rien n'est envoyé au jeu. Clé `AujourdhuiEnJeu` (oui par défaut) pour le couper.

**0.7.0** : pose de la semaine d'entraînement d'équipe et écoute des actions (`src/TrainingPlacer.cs`, `src/ActionListener.cs`).
- Quand le joueur clique sur « Envoyer la semaine à FM27 » (écran Entraînement), FM Immersion écrit le programme dans
  `schedules` puis dépose `<Dossier>\fmimmersion-entrainement.json` (`fmi-entrainement/1` : `key`, `schedule`, `monday`).
  Le plugin le relit toutes les 5 s, attend une partie chargée hors match et hors lecture complète, puis fait ce que fait
  le joueur : import du fichier dans les « Programmes personnalisés » (événement envoyé à l'application avec la ligne du
  fichier prise dans `AddOnsList`, contextes `SelectedSaveMethod` et `AddOnType=SCHEDULE_TYPE_HANDLER`), puis assignation
  au lundi demandé dans le calendrier de l'équipe première (`GameCurrentManager/TrainingCalendar{team}`, catégorie de
  type 7, ligne de `TrainingSchedules`, état « contrôle humain accepté » qui évite la fenêtre de responsabilité). La
  semaine en cours est relue avant et après (`TeamTraining/CurrentWeekTraining`). Compte rendu dans
  `<Dossier>\fmimmersion-entrainement-reponse.json` (`fmi-entrainement-reponse/1` : `status` pending/ok/error, `step`,
  `message`, `weekBefore`/`weekAfter`), affiché par l'appli. Semaine en cours et deux suivantes seulement ; le joueur
  sauvegarde lui-même. Sans réponse en 2 minutes, l'appli retire la demande (rien n'est posé plus tard sans prévenir).
- Méthode reprise de **L'Adjoint 27** (alexjvsoftware, licence MIT, https://github.com/alexjvsoftware/L-Adjoint-27,
  `Explorer/Phase10Apply.cs`, `TrainingControlOverride.cs`) et réécrite : identifiants des deux événements, clés hachées
  des paquets, contournement de la fenêtre de responsabilité. Aucun fichier de L'Adjoint 27 n'est copié.
- Types du jeu absents des modèles de compilation (`GameDate`, `GameInteropSubsystem`, `DynamicReference`, création
  générique d'une valeur) : pris par réflexion, pour qu'un changement du jeu donne un message d'erreur et non un plantage.
- `EcouteActions` (coupé par défaut) : outil d'étude. Chaque événement que l'interface envoie au jeu est noté dans
  `<Dossier>\archivix-actions.jsonl` (nom, cible, paquet détaillé avec les noms des propriétés), 3 000 lignes au plus par
  lancement. Seul crochet du plugin (`EventSubsystem.SendEvent`, en lecture). But : relever ce que le jeu reçoit quand le
  joueur choisit un titulaire ou change l'entraînement individuel d'un joueur, pour automatiser ensuite le onze et
  l'entraînement individuel de la même façon.
- **Non encore essayé en jeu** : à compiler sur le PC avec les vraies DLL d'interop (les signatures des nouveaux membres
  des modèles, `TypedValue.Create(string)`, indexeur et `ContainsKey` de `Dictionary`, `Count` et `Add` de `List`, y sont
  vérifiées), puis essai sur une copie de sauvegarde.

**0.7.1** : avec `EcouteActions`, le plugin écrit aussi `archivix-evenements.txt` au lancement : la liste de tous les
événements que l'interface peut envoyer au jeu (nom = numéro, énumération `InteropEventIDs`), en lecture seule. Le relevé
`archivix-actions.jsonl` note aussi le type de chaque valeur. But : retrouver les événements du onze de départ et de
l'entraînement individuel sans avoir à les deviner.

**0.7.2** : la pose de la semaine compare le nom du fichier du dossier `schedules` sans « .fmf » seulement (avant, un point
dans le nom, comme « 13.11 », était pris pour une extension et le programme n'était pas trouvé). Essai en jeu du 12/12/2026 :
compile avec les vraies DLL, la pose échouait seulement sur ce nom.

**0.8.0** : skin « Feuille de match » de FM Immersion pour nos écrans en jeu (`Feuille.cs`) : papier clair, encre bleu
nuit, surligneur ambre, filets et tampons, comme l'appli. Création originale, aucun fichier du jeu modifié, rien de repris
d'un autre skin : cohabite avec les skins installés (ils changent les écrans de FM, nous ajoutons les nôtres par-dessus).
F7 ouvre quatre onglets : Aujourd'hui (prochain match, mot de l'adjoint, une), Gazette (articles du numéro page par page),
Dépêches (trois dernières semaines), Avant-match (lieu, classement, entraîneur et buteurs adverses, avis du jeu). Fichier
`fmimmersion-aujourdhui.json` au format `fmi-aujourdhui/2` (le format /1 reste lu). La conférence de presse (F8) prend
le même habillage. Aucune nouvelle méthode d'interop : seulement les styles déjà utilisés, compilés avec les modèles.

**0.19.0, « la décision d'abord »** (19/12/2026, après « par poste ? », « rien ne me dit que c'est un bon joueur, ou un profil sous-coté » et « la hiérarchisation des informations ») : l'écran Recrutement se lit dans l'ordre d'une décision. La liste est rangée par poste, du gardien à l'attaque, avec sous chaque poste le joueur d'en face chez nous ; chaque carte dit ce que la cible apporte au onze, ce qu'elle vaut, son prix, et un liseré donne sa fiabilité. Au centre, sous le verdict, cinq réponses courtes et colorées : niveau, valeur, fiabilité, note de projet, identité du club. Viennent ensuite les preuves : le duel sur les qualités du rôle (en-tête sur une ligne), « Est-ce un bon coup ? » (rang au poste chez nous, écart au niveau du onze, prix face à ce niveau, âge ; bloc `worth` de chaque joueur, `recruit-ingame.ts`) et « Peut-on compter sur lui ? ». Le détail des attributs reste en dessous. La lettre géante et la liste des rivaux du duel disparaissent. **Stats de match des joueurs suivis** : le plugin lit pour chaque cible les mêmes stats de saison que pour l'effectif (clés `stat_…` de la section `joueur` de `chemins.json`, écrites dans `stats` de la cible, une fois par date de jeu) ; l'appli les situe face aux joueurs de la même ligne chez nous (bloc `data`), et l'écran les montre en barres à la place du terrain. Lecture seule ; à confirmer en jeu que FM27 répond pour les joueurs d'autres clubs. Une section `cible` de `chemins.json` ajoute d'autres propriétés par joueur suivi sans recompiler. **Sonde par fichier** (test seulement, dossier `fmimmersion-ecrans`) : `sonde.demande`, une liste JSON de `{ path, item, prop }`, `{ type }` ou `{ q }`, fait écrire `sonde.reponse.json` par la sonde en lecture seule de l'API locale ; elle sert à trouver une donnée du jeu (classement, staff, finances) sans le relancer, puis à l'ajouter à `chemins.json`.

**0.20.0, « trois questions et une conclusion »** (19/12/2026, après « la page est mal organisée », « il manque un truc » et « tous les joueurs sont A avec plusieurs couleurs ») : la fiche du joueur suivi tient en un bandeau (vignette, nom, verdict, cinq réponses courtes avec leur raison) et trois colonnes : « Est-ce un bon coup ? » avec ses stats de match, le duel face à notre joueur avec les attributs du rôle, « Peut-on compter sur lui ? » avec l'identité du club et l'argent. En tête, la **conclusion de l'adjoint** (bloc `call` de chaque joueur, `recruit-ingame.ts` : fonce, bonne affaire, à négocier, à observer, hors budget, passe ton tour, renfort de banc) avec sa raison et le prix à viser. Dans la liste, la lettre multicolore est remplacée par le niveau chiffré dans le rôle, et chaque carte n'a plus qu'une couleur, celle de la conclusion. Sans appli à jour, la vue retombe sur le verdict de valeur.

**0.21.0, « les besoins d'abord »** (19/12/2026, après « c'est mieux mais il manque un truc », choix « Les besoins de mon effectif ») : au-dessus de la fiche, une bande des onze postes du onze (bloc `needs` de `recruit`, `recruitNeeds` dans `recruit-ingame.ts`) : titulaire, note dans le rôle colorée face à la moyenne du onze, rang d'urgence (N° 1 à 3), meilleure piste suivie avec son gain, doublure. Une phrase dit par où commencer. Un clic sur un poste ouvre sa meilleure piste. Sans ce bloc, l'écran reste celui de la 0.20.0. Le niveau d'un poste est celui du meilleur joueur disponible qu'on peut y mettre (titulaire du projet ou autre joueur non blessé, chacun pour un seul poste). **Circuit d'essai local** (test seulement) : si `essai-aujourdhui.json` est posé dans `BepInEx\config\fmimmersion-ecrans`, les vues lisent ses blocs avant ceux de l'appli (`Vues.cs`), ce qui permet d'essayer un calcul de l'appli sans publier de version ; retirer le fichier rend la main à l'appli.

**0.22.0, « un seul point de comparaison »** (19/12/2026, après « c'est brouillon mais il y a de la data ») : l'appli juge chaque cible contre le meilleur joueur disponible du poste (`seatsOf` et `judgeTargets` dans `recruit-ingame.ts`), le même joueur pour le verdict, le duel, la valeur, la conclusion et la bande des besoins ; avant, le verdict comparait au titulaire du projet et la bande au meilleur disponible, d'où des écrans qui disaient « Fonce » et « pas mieux que les tiens » à la fois. Côté vue : bande des besoins plus basse, en gris pour les postes qui tiennent et en couleur pour ceux à renforcer, une seule ligne sous le nom (la piste qui ferait mieux, sinon l'alerte de doublure) ; lignes « pas lu » retirées des preuves ; identité comptée sur les règles vérifiables ; initiales à la place d'une photo absente. **Observer et Rejeter** (après « il faudrait un bouton pour observer et un bouton pour rejeter directement ») : deux boutons en bas de la fiche. Les choix sont gardés dans `fmimmersion-recrutement-choix.json` du dossier du plugin (`fmi-recrutement-choix/1`, listes `rejected` et `watch`, `RecruitChoices` dans `Recrue.cs`). Un rejeté sort de la liste tout de suite ; l'appli relit le fichier (`fm_read_recruit_choices`) et l'écarte de ses cibles, puis le plugin l'oublie quand l'appli ne l'envoie plus. Un joueur à observer est marqué et remonte en tête de son poste. Rien n'est envoyé au jeu : sa propre sélection et ses recruteurs ne bougent pas (l'action du jeu `PersonScoutPlayersClub` existe, à brancher après essai sur une copie de sauvegarde).

**0.22.0, écran Tactiques** (19/12/2026, après « on a des bonnes idées dans l'application il faut les porter ») : `Tactique.cs` couvre le planificateur du jeu (écran dont le nom commence par « Tactic ») avec la tactique jouée jugée sur ses matchs, calculée par l'appli (`tactic-ingame.ts`, bloc `tactic`, même calcul que l'écran Tactique : `matchReview`, `teamAdvice`, `tacticTodo`, `tacticGap`, `matchPlan`, `oppositionInstructions`, `effectiveness`). En tête la conclusion de l'adjoint et les chiffres (bilan, points, buts, xG, possession, efficacité) ; à gauche « À changer dans FM27 » (une même consigne individuelle à changer chez plusieurs joueurs tient sur une ligne), les constats des matchs et les jauges du jeu ; au centre le onze sur un terrain, chaque poste coloré par son verdict, et les postes à surveiller ; à droite les réglages et l'écran Adversaire contre le prochain club. « Écran du jeu » rend le planificateur, une pastille ramène la page. Lecture seule.

**Choix du onze et du banc** (20/12/2026, « je peux pas choisir qui mettre sur le terrain ou le banc ») : `Compo.cs` (`GameLineup`) lit la sélection du jeu (`PlayerFromTeamSelectionIndex`, masque du poste) et, sur clic du joueur dans « Mettre à sa place », envoie la même commande de glisser-déposer que l'écran du jeu (`EventFmxSwapPlayers` vers la tactique de l'équipe, relevée dans `archivix-actions.jsonl`). La sélection est lue hors de l'écran Tactiques du jeu (tactique rendue par l'équipe, `Tactic{Boolean=true}` ; le jeu ne répond pas quand son écran est ouvert), gardée, mise à jour à chaque échange et relue en quittant l'écran. Jamais pendant un match ; le joueur sauvegarde lui-même.

**0.18.0, « les vues rechargeables »** (19/12/2026, pour tester le skin sans redémarrer FM27 à chaque essai) : les vues posées sur les écrans du jeu (accueil, Effectif, Recrutement) passent dans `src/ecrans/`, sans classe Unity injectée, et sont tenues par `Ecrans.cs`. Chez les joueurs rien ne change : elles sont compilées dans le plugin. En test, si `BepInEx\config\fmimmersion-ecrans\ArchivixEcrans.dll` existe (`ecrans/ArchivixEcrans.csproj`, mêmes sources), le plugin le lit en mémoire sans le verrouiller, remplace ses vues par celles-là et le relit dès qu'il change ; toucher `capture.demande` dans ce dossier fait écrire `capture.png`, une image de la fenêtre du jeu. Les blocs `recruit` et `effectif` sont lus par les vues elles-mêmes (`Vues.cs`) : un nouveau champ se recharge aussi. Ce qui reste hors rechargement : le cadre du haut, « Le Temps », la lecture du fichier.

**0.17.0, « la donnée avant le visage »** (19/12/2026, après « la grosse tête, ça ne donne pas de data » et « qu'on sache rapidement si le joueur est fiable ») : sur l'écran Recrutement, le visage passe en vignette et le centre montre tous les attributs du joueur suivi par famille, face au joueur du duel (vert : meilleur, rouge : moins bon, point ambre : l'attribut pèse dans le rôle du projet), puis « Peut-on compter sur lui ? » : connaissance du recrutement, personnalité, sérieux au travail, physique pour tenir la saison, sa saison, avec un verdict (fiable, à vérifier, risqué, trop peu connu). Une ligne non lue le dit. Blocs `attrs` et `trust` de chaque joueur du bloc `recruit`.

**0.16.0, « l'effectif en données »** (19/12/2026, après « la data c'est important, il faut que l'information soit rapide ») : `Effectif.cs`. Sur l'écran Effectif du jeu, quand FM Immersion écrit le bloc `effectif` de `fmimmersion-aujourdhui.json` (`squad-ingame.ts`), tout l'effectif tient en une table : note de projet de A à E, forme, rythme, minutes, buts, note moyenne, puis dix stats de match colorées par le rang du joueur dans sa ligne (vert : meilleur quart, rouge : moins bon quart). À droite, le joueur choisi en « scène » : ce qui fait sa note, ses points forts et faibles en match. Lecture seule. « Écran du jeu » rend l'Effectif de FM27, une pastille ambre ramène la table ; « Le Temps » s'ouvre par un bouton de la table.

**0.15.0, « l'accueil en scène »** (19/12/2026) : `Accueil.cs`. Le Portail du jeu devient un vrai accueil dans le visuel « scène » : le prochain match en affiche (nos couleurs en halo, le visage de notre buteur et de celui d'en face, les deux noms en très grand, la date et l'enjeu en bannière), le mot de l'adjoint, ce qu'il y a à trancher, les joueurs à surveiller, les matchs à venir et la gazette. Lecture seule, avec les données déjà écrites par FM Immersion. « Écran du jeu » rend le Portail (messages), une pastille ambre ramène l'accueil. La vue en lignes « Le Temps » quitte le Portail : elle s'ouvre depuis l'Effectif par une pastille, l'écran du jeu reste là par défaut, et elle ne simule plus aucun clic.

**0.14.0, « le cadre »** (19/12/2026, après « je veux que vous réinventiez toute l'interface ») : `Cadre.cs`. La barre du haut de FM27 est redessinée sur tous les écrans : fond presque noir à la place du dégradé du club, menu du club en capitales (écran en cours en ambre), bouton pour avancer en ambre. Rien n'est remplacé ni simulé : nos libellés sont posés par-dessus les boutons du jeu et laissent passer la souris, le clic arrive au vrai bouton. Le texte est celui du jeu, relu à l'écran ; s'il n'est pas lisible, le cadre n'est pas posé. Retiré pendant un match et par F9.

**0.14.0, « Rentre-t-il chez nous ? »** : `Recrue.cs`. Sur l'écran Recrutement du jeu, quand FM Immersion écrit le bloc `recruit` de `fmimmersion-aujourdhui.json` (calculé par la Feuille du jour : `recruit-ingame.ts`, `identity.ts`), la vue prend la place de l'écran, en « scène » (visuel validé par le joueur le 19/12/2026 : le joueur choisi au centre sur un halo aux couleurs du club, sa note de projet en très grand, le verdict en bannière, le duel au poste contre le titulaire, sa place sur un terrain en perspective, l'identité du club en tampons OUI ou NON, l'argent ; la liste à gauche ; halo, bannière et terrain sont des textures faites en mémoire, une fois) : chaque joueur suivi avec ce qu'il apporte au onze du projet (titulaire, doublure, rien), sa note de projet de A à E, ce qu'il respecte de l'identité du club (culture voulue par la direction, lignes numérotées : carré vert, rouge ou vide quand on ne sait pas juger) et son prix face au budget. Lecture seule. « Écran du jeu » la retire, une pastille ambre la ramène, F9 rend le jeu d'origine.

**0.13.0, prototype « Le Temps »** (19/12/2026, direction validée par le joueur après le rejet de « La Marge ») : `Temps.cs`. Quand FM Immersion écrit le bloc `time` dans `fmimmersion-aujourdhui.json`, la vue prend toute la place sous la barre du menu du jeu sur le Portail : une ligne de jours (10 avant aujourd'hui, 24 après), les matchs, une ligne par joueur (minutes jouées, forme et rythme du jour, note), les échéances, l'argent, le classement, la gazette, et en bas le moment choisi (un match ou un joueur). Lecture seule. Seul geste vers le jeu, sur clic : le passage vers Effectif, Recrutement ou Club et le retour, par un clic simulé sur le bouton du menu du jeu (événements UI Toolkit, trois méthodes essayées, résultat au journal). La case du Portail et la marge ne sont plus posées quand la vue est là. F9 rend le jeu d'origine.

**0.12.0, fondations de « La Marge »** (19/12/2026, cahier de conception validé par le joueur) : l'habillage en mémoire est retiré (`SkinPalette.cs` et `SkinChrome.cs` supprimés : plus aucune couleur repeinte ni élément du jeu retouché, donc plus aucun balayage de l'interface). `Skin.cs` : F9 retire ou remet tout ce que le plugin pose (marge, repères, case du Portail) ; une erreur remet d'abord le jeu d'origine ; la page du Portail est construite avant de cacher le contenu du jeu ; visages chargés hors du thread du jeu, un décodage par image, 48 en cache au plus ; coût par image noté au journal avec `SkinMesure`.

**0.9.0** : skin FM Immersion, couche « palette » (`SkinPalette.cs`, réglage `SkinEnJeu`, coupé par défaut, expérimental).
FM27 décrit ses couleurs dans des feuilles de style UI Toolkit en mémoire, dont une feuille de variables commune
(`FigmaStyleVariables`, 805 couleurs, relevée hors jeu le 19/12/2026). Le plugin remplace dans leurs tables de couleurs
la famille des violets (teinte 235° à 335°) : foncés en bleu nuit, vifs en ambre soutenu, clairs en ambre pâle ; le
reste ne bouge pas, ni les feuilles des compétitions sous licence. Aucun fichier du jeu n'est modifié, F9 remet le
thème d'origine, retirer le réglage annule tout. Membres d'interop utilisés (présents dans les vraies DLL, vérifiés
hors jeu) : `StyleSheet.colors`, `contentHash`, `MarkAsChanged()`, `VisualElement.IncrementVersion(VersionChangeType)`,
`Object.GetInstanceID()`, `Keyboard.f9Key`. **Non encore essayé en jeu** : à vérifier, que les écrans déjà ouverts
se repeignent bien (sinon, seuls les écrans ouverts ensuite le seront).

**0.12.0, skin « Direct TV »** (`Direct.cs`, direction choisie par le joueur le 19/12/2026) : l'habillage d'une soirée de
match à la télévision. Bandeaux penchés rouge / blanc / bleu, très gros titres, portraits sur fond bleu avec numéro et
synthé blanc, fil blanc en bas du Portail, fond de plateau derrière tous les écrans. UI Toolkit n'incline pas un
élément : les bords penchés sont de petites textures triangulaires faites en mémoire. Police des titres : Big Shoulders
Display ExtraBold (SIL Open Font License 1.1, `assets/BigShouldersDisplay-OFL.txt`), embarquée dans la DLL, copiée dans
`BepInEx\cache` et chargée par `FontAsset.CreateFontAsset` ; si le jeu la refuse, les titres gardent la police de son
menu. Sur tous les écrans hors match (`TodayWindow.Frame`) : bandeau d'antenne sous les barres du jeu (écran ouvert, club,
prochain match) et fil blanc des dépêches en bas, les écrans du jeu étant resserrés par une marge intérieure sur `MenuBody`
et `ReportBody` ; en-têtes de tableaux (`ScrollView_Headers`) en bandeau bleu, sélecteur actif en rouge, boutons discrets en
bleu (`SkinChrome`). Relevés par zone dans `fmimmersion-skin-releves-3`. Dans l'Effectif, « La compo du coach » remplace « Ton onze » (numéro de maillot dans `squad.players[].num`, appli
0.1.271). **Non encore essayé en jeu.**

**0.11.0, « Ton onze »** (`TodayWindow.cs`, `AttachSquad`) : dans l'écran Effectif du jeu, un bandeau posé en tête de la
case `FirstTeamOverview` montre les portraits des titulaires (pack de visages) et le verdict de l'adjoint sous chacun
(bloc facultatif `squad` de `fmimmersion-aujourdhui.json`, écrit par l'appli 0.1.269). Le tableau du jeu est descendu
de la hauteur du bandeau, rien n'est retiré.

**0.10.0, habillage** (`SkinChrome.cs`, avec `SkinEnJeu`) : les écrans du jeu prennent l'allure « Jour de match » par des
styles posés sur leurs éléments : barres du haut sans le dégradé du club (fond presque noir, filet ambre), fond des
écrans bleu nuit. Les panneaux sont reconnus à leur style calculé (fond sombre, angles arrondis) plutôt qu'à leur nom :
angles vifs partout (sauf pastilles et ronds), panneaux bleu nuit à liseré ambre, cases de la grille des écrans d'accueil
(`GridLayoutElementContent`) dotées du même panneau, titres de blocs en ambre. Un relevé de chaque écran (diagnostic)
est écrit une fois dans `BepInEx\config\fmimmersion-skin-releves-2`.

**0.10.0** : accueil « Jour de match » (`Affiche.cs`, `TodayWindow.cs`), fondu dans l'interface du jeu, sans touche ni
fenêtre : il prend la place de la grande case du Portail de FM27 (`PortalAdaptiveContent`), avec la police du menu du
jeu ; le bouton « Vue du jeu » remontre le contenu d'origine, resté intact dessous. Tant que l'appli n'a rien écrit, le
Portail n'est pas touché. Attention : une compilation `-p:Stubs=true` ne tourne pas en jeu (types de style différents), il faut
compiler avec les vraies DLL du jeu. Contenu : affiche du prochain match (notre club en ambre), duel de notre buteur et du leur (photo lue sur le PC du
joueur par `ImageConversion.LoadImage`, chemin donné par l'appli dans le bloc facultatif `poster`, initiale en grand
sans photo), mot de l'adjoint, cartes gazette, dépêches et avant-match, fil en bas. Gazette et dépêches en colonne de
lecture sombre. La conférence de presse garde la feuille de papier. Toujours rien d'envoyé au jeu.
