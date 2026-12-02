## Metadata
mod-title = nuRA2 (Red Alert 2)
mod-windowtitle = nuRA2

## Engine & Chrome
loadscreen-loading = Carving wooden nickels..., Preparing paratroopers..., Welcoming you to Texas..., Optimizing helium mix..., Receiving thoughts..., Igniting boosters...
support-power-timer = { $player }: { $support-power } ({ $time })

## Tilesets
tileset-temperate = Temperate
tileset-snow = Snow
tileset-urban = Urban

## Hotkeys
hotkey-description-productiontypebuilding = Building Tab
hotkey-description-productiontypedefense = Defense Tab
hotkey-description-productiontypeinfantry = Infantry Tab
hotkey-description-productiontypevehicle = Vehicle Tab
hotkey-description-productiontypeaircraft = Aircraft Tab
hotkey-description-productiontypenaval = Naval Tab

## ingame-observer.yaml
button-observer-options = Options (Esc)
label-economy-stats-harvesters-header = Harvesters

## ingame-player.yaml
button-command-bar-force-move =
    .tooltip = Force Move
    .tooltipdesc =
    Selected units will move to the desired location
     - Default activity for the target is suppressed
     - Vehicles will attempt to crush enemies at the target location

    Left-click icon then right-click on target.
    Hold <(Alt)> to activate temporarily while commanding units.

button-command-bar-force-attack =
    .tooltip = Force Attack
    .tooltipdesc =
    Selected units will attack the targeted unit or location
    ignoring their default activity for the target.

    Left-click icon then right-click on target.
    Hold <(Ctrl)> to activate temporarily while commanding units.

button-command-bar-deploy =
    .tooltip = Deploy
    .tooltipdesc =
    Selected units will perform their default deploy activity
     - MCVs will unpack into a Construction Yard
     - Construction Yards will re-pack into a MCV
     - Transports will unload their passengers
     - Demolition Trucks and Terrorists will self-destruct
     - Aircraft will return to base

    Acts immediately on selected units.

button-top-buttons-debug-tooltip = Debug Menu
button-top-buttons-repair-tooltip = Repair
button-top-buttons-beacon-tooltip = Place Beacon
button-top-buttons-sell-tooltip = Sell

button-production-types-buildings-tooltip = Buildings
button-production-types-support-tooltip = Support
button-production-types-infantry-tooltip = Infantry
button-production-types-vehicles-tooltip = Vehicles
button-production-types-aircraft-tooltip = Aircraft
button-production-types-naval-tooltip = Naval

## mainmenu.yaml
label-ra2-mainmenu-subtitle = Red Alert 2
label-ra2-main-menu-title = Main Menu
button-ra2-main-singleplayer = Single Player
button-ra2-main-internet = Internet
button-ra2-main-network = Network
button-ra2-main-options = Options
button-ra2-main-movies-credits = Movies & Credits
button-ra2-main-exit = Exit Game

button-ra2-single-new-campaign = New Campaign
button-ra2-single-load-saved-game = Load Saved Game

button-ra2-movies-play-movies = Play Movies
button-ra2-movies-view-credits = View Credits
button-ra2-movies-stop = Stop

label-ra2-status-default = Establishing Battlefield Control. Select an option to begin.
label-ra2-status-singleplayer = Play a Story Campaign, Skirmish game, saved game, or replay.
label-ra2-status-internet = Play a game on the Internet or connect by Direct IP.
label-ra2-status-network = Play a Local Area Network game with nearby players.
label-ra2-status-options = Adjust gameplay, controls, display, audio, and keyboard options.
label-ra2-status-movies-credits = Play game movies, listen to the soundtrack, and view credits.
label-ra2-status-extras = Open the Map Editor, Asset Browser, and Content Manager.
label-ra2-status-exit = Quit Red Alert 2.
label-ra2-status-new-campaign = Begin a single player Story Campaign or Boot Camp training.
label-ra2-status-load-saved-game = Load a previously saved game.
label-ra2-status-skirmish = Play against the computer head-to-head.
label-ra2-status-replays = Watch recorded skirmish and multiplayer replays.
label-ra2-status-play-movies = View Red Alert 2 cinematics and installed game movies.
label-ra2-status-music = Listen to the Red Alert 2 soundtrack.
label-ra2-status-credits = View nuRA2, upstream engine, and original game credits.
label-ra2-status-map-editor = Create new battlefields or edit existing maps.
label-ra2-status-asset-browser = Inspect sprites, voxels, audio, and video assets.
label-ra2-status-manage-content = Manage legally owned Red Alert 2 and Yuri's Revenge game files.
label-ra2-status-new-map = Create a blank map in the Map Editor.
label-ra2-status-load-map = Open an existing map in the Map Editor.
label-ra2-status-back-main = Return to the Main Menu.
label-ra2-status-back-extras = Return to the Extras menu.

dialog-ra2-exit =
    .title = Exit Game
    .prompt = Are you sure you want to exit Red Alert 2?
    .confirm = Exit Game
    .cancel = Cancel

## settings.yaml
button-ra2-panel-controls = Controls
button-ra2-panel-keyboard = Keyboard

## load-game-browser.yaml
label-ra2-no-saved-games = No saved games found.

## campaign.yaml
label-ra2-campaign-title = Select Campaign
button-ra2-campaign-allied = Allied Campaign
button-ra2-campaign-soviet = Soviet Campaign
button-ra2-campaign-bootcamp = Boot Camp
label-ra2-campaign-difficulty = Difficulty
button-ra2-difficulty-easy = Easy
button-ra2-difficulty-normal = Normal
button-ra2-difficulty-hard = Hard
button-ra2-campaign-mission-browser = Mission Browser
button-ra2-campaign-start = Start Campaign

label-ra2-campaign-allied-subtitle = 12 Missions — Operation: Lone Guardian to Chrono Storm
label-ra2-campaign-allied-briefing = Soviet forces have launched a full-scale surprise invasion of the United States. Take command of Allied forces under General Carville and President Dugan, repel the Red Army, secure Albert Einstein's Chronosphere technology, and strike Moscow to end the war.

label-ra2-campaign-soviet-subtitle = 12 Missions — Operation: Red Dawn to Polar Storm
label-ra2-campaign-soviet-briefing = Premier Romanov and his psychic advisor Yuri have ordered an all-out assault across North America and Europe. Lead the Red Army from Washington D.C. to Paris and beyond, crush Allied resistance, and establish total Soviet supremacy.

label-ra2-campaign-bootcamp-subtitle = Tactical Training — Basic & Advanced Operations
label-ra2-campaign-bootcamp-briefing = Complete tactical exercises covering base construction, ore harvesting, power management, infantry garrisoning, combined-arms assaults, and battlefield command before entering active combat.

label-ra2-campaign-status-ready = { $count ->
        [one] 1 mission available. Difficulty: { $difficulty }.
       *[other] { $count } missions available. Difficulty: { $difficulty }.
    }
label-ra2-campaign-status-in-development = Selected difficulty: { $difficulty }. Retail campaign mission triggers are in development; custom missions placed in your maps folder can be played via Mission Browser.
tooltip-ra2-campaign-start-disabled = No playable missions are currently installed for this campaign.
tooltip-ra2-campaign-mission-browser-disabled = No campaign or custom mission maps are currently installed.

## movies.yaml
label-ra2-movies-header-playable = Playable Videos
label-ra2-movies-header-retail = Retail Cinematics
label-ra2-movie-intro-title = Red Alert 2 Intro
label-ra2-movie-intro-desc = Opening full-motion video sequence depicting the Soviet invasion of the United States and the start of World War III.
label-ra2-movie-allied-title = Allied Campaign Movies
label-ra2-movie-allied-desc = Allied briefings, mission transitions, and victory cinematics featuring General Carville, Agent Tanya, Lt. Eva, and Professor Einstein.
label-ra2-movie-soviet-title = Soviet Campaign Movies
label-ra2-movie-soviet-desc = Soviet briefings, mission transitions, and victory cinematics featuring Premier Romanov, Lt. Zofia, General Vladimir, and Yuri.
label-ra2-movie-yr-title = Yuri's Revenge Movies
label-ra2-movie-yr-desc = Expansion intro and campaign briefings for Yuri's Revenge.
label-ra2-movie-source-detected = Retail archive detected: { $archive }
label-ra2-movie-source-missing = Retail archive not found: { $archive }
label-ra2-movie-source-playable = Mounted playable video
label-ra2-movie-status-ready = Ready for playback. Click Play to watch.
label-ra2-movie-status-bink-pending = Retail archive { $archive } was detected on disk. Native Bink (.bik) video playback is planned for a future update.
label-ra2-movie-status-archive-missing = Archive { $archive } was not found in your Red Alert 2 installation. Use Extras > Manage Content to configure retail files.
