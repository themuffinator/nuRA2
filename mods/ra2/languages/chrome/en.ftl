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
button-ra2-toggle-ra2 = Red Alert 2
button-ra2-toggle-yr = Yuri's Revenge
tooltip-ra2-toggle-ra2 = Switch to classic Red Alert 2 (v1.006) rules, campaigns, factions, and soundtrack.
tooltip-ra2-toggle-yr = Switch to Yuri's Revenge expansion with Yuri's Army, new units, superweapons, theaters, and soundtrack.
tooltip-ra2-toggle-yr-unavailable = Yuri's Revenge retail archives (ra2md.mix, langmd.mix) were not detected. Use Extras > Manage Content to configure them.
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
button-ra2-movies-pause = Pause
button-ra2-movies-resume = Resume
button-ra2-movies-fullscreen = Fullscreen
checkbox-ra2-movies-subtitles = Subtitles
button-ra2-movies-scale-bilinear = Scaling: Smooth
button-ra2-movies-scale-integer = Scaling: Integer
button-ra2-movies-scale-nearest = Scaling: Sharp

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
button-ra2-campaign-continue = Continue Campaign
label-ra2-campaign-timer-default = Time Remaining
label-ra2-next-mission = Next Mission: { $title }
button-ra2-next-mission-continue = Continue to Next Mission

label-ra2-campaign-allied-subtitle = 12 Missions — Operation: Lone Guardian to Chrono Storm
label-ra2-campaign-allied-briefing = Soviet forces have launched a full-scale surprise invasion of the United States. Take command of Allied forces under General Carville and President Dugan, repel the Red Army, secure Albert Einstein's Chronosphere technology, and strike Moscow to end the war.
label-yr-campaign-allied-subtitle = 7 Missions — Operation: Time Shift to Brain Dead
label-yr-campaign-allied-briefing = Yuri has emerged from the shadows with a global network of Psychic Dominators ready to enslave humanity. Use Professor Einstein's Time Machine in San Francisco to travel back in time, rally Allied forces, and stop Yuri before his psychic empire can rise.

label-ra2-campaign-soviet-subtitle = 12 Missions — Operation: Red Dawn to Polar Storm
label-ra2-campaign-soviet-briefing = Premier Romanov and his psychic advisor Yuri have ordered an all-out assault across North America and Europe. Lead the Red Army from Washington D.C. to Paris and beyond, crush Allied resistance, and establish total Soviet supremacy.
label-yr-campaign-soviet-subtitle = 7 Missions — Operation: Time Shift to Head Games
label-yr-campaign-soviet-briefing = Betrayed by Yuri and pushed back to the brink, the Soviet Union seizes the Allied Time Machine to rewrite history. Command the Red Army across the globe — and even to the Moon — to crush both Yuri's psychic legion and the Allies.

label-ra2-campaign-bootcamp-subtitle = Tactical Training — Basic & Advanced Operations
label-ra2-campaign-bootcamp-briefing = Complete tactical exercises covering base construction, ore harvesting, power management, infantry garrisoning, combined-arms assaults, and battlefield command before entering active combat.

label-ra2-campaign-status-ready = { $count ->
        [one] 1 mission available — Next: { $next }. Difficulty: { $difficulty }.
       *[other] { $count } missions available — Next: { $next }. Difficulty: { $difficulty }.
    }
label-ra2-campaign-status-progress = { $count ->
        [one] { $completed } of 1 mission completed — Next: { $next }. Difficulty: { $difficulty }.
       *[other] { $completed } of { $count } missions completed — Next: { $next }. Difficulty: { $difficulty }.
    }
label-ra2-campaign-status-in-development = Selected difficulty: { $difficulty }. Retail campaign archives (maps01.mix, maps02.mix, mapsmd03.mix) were not found; use Extras > Manage Content or play custom missions via Mission Browser.
tooltip-ra2-campaign-start-disabled = No playable missions are currently installed for this campaign.
tooltip-ra2-campaign-mission-browser-disabled = No campaign or custom mission maps are currently installed.

## movies.yaml
label-ra2-movies-header-intro = Intro & Logos
label-ra2-movies-header-allied = Allied Campaign (RA2)
label-ra2-movies-header-soviet = Soviet Campaign (RA2)
label-ra2-movies-header-yr = Yuri's Revenge
label-ra2-movies-header-playable = Other Videos
label-ra2-movies-header-missing = Missing Retail Archives
label-ra2-movie-westwood-logo-title = Westwood Studios Logo
label-ra2-movie-westwood-logo-desc = Classic Westwood Studios animated logo sequence.
label-ra2-movie-ea-westwood-logo-title = EA / Westwood Logo
label-ra2-movie-ea-westwood-logo-desc = Electronic Arts and Westwood Studios opening logo from Yuri's Revenge.
label-ra2-movie-intro-title = Red Alert 2 Intro
label-ra2-movie-intro-desc = Opening full-motion video sequence depicting the Soviet invasion of the United States and the start of World War III.
label-ra2-movie-yr-intro-title = Yuri's Revenge Intro
label-ra2-movie-yr-intro-desc = Opening cinematic for Yuri's Revenge introducing Yuri's Psychic Dominator plan and Einstein's Time Machine.
label-ra2-movie-trailer-title = Emperor: Battle for Dune Trailer
label-ra2-movie-trailer-desc = Bonus retail disc trailer included with Red Alert 2.
label-ra2-movie-title-loop-title = Main Menu Animation ({ $variant })
label-ra2-movie-title-loop-desc = Animated main menu backdrop loop from the retail installation.
label-ra2-movie-allied-mission-briefing = Allied Mission { $mission } Briefing
label-ra2-movie-allied-mission-briefing-desc = Fullscreen Red Alert 2 Allied campaign briefing sequence for Mission { $mission }.
label-ra2-movie-allied-mission-scene = Allied Mission { $mission } Cutscene ({ $part })
label-ra2-movie-allied-mission-scene-desc = Fullscreen Red Alert 2 Allied campaign cinematic transition.
label-ra2-movie-allied-ending = Allied Victory Ending ({ $part })
label-ra2-movie-allied-ending-desc = Red Alert 2 Allied campaign finale cinematic.
label-ra2-movie-allied-radar = Allied Mission { $mission } Radar ({ $part })
label-ra2-movie-allied-radar-desc = In-mission sidebar radar video transmission for Allied Mission { $mission }.
label-ra2-movie-soviet-mission-briefing = Soviet Mission { $mission } Briefing
label-ra2-movie-soviet-mission-briefing-desc = Fullscreen Red Alert 2 Soviet campaign briefing sequence for Mission { $mission }.
label-ra2-movie-soviet-mission-scene = Soviet Mission { $mission } Cutscene ({ $part })
label-ra2-movie-soviet-mission-scene-desc = Fullscreen Red Alert 2 Soviet campaign cinematic transition.
label-ra2-movie-soviet-ending = Soviet Victory Ending ({ $part })
label-ra2-movie-soviet-ending-desc = Red Alert 2 Soviet campaign finale cinematic.
label-ra2-movie-soviet-radar = Soviet Mission { $mission } Radar ({ $part })
label-ra2-movie-soviet-radar-desc = In-mission sidebar radar video transmission for Soviet Mission { $mission }.
label-ra2-movie-yr-allied-briefing = YR Allied Mission { $mission } Briefing
label-ra2-movie-yr-allied-briefing-desc = Fullscreen Yuri's Revenge Allied campaign briefing for Mission { $mission }.
label-ra2-movie-yr-allied-scene = YR Allied Mission { $mission } Cutscene ({ $part })
label-ra2-movie-yr-allied-scene-desc = Fullscreen Yuri's Revenge Allied campaign cinematic transition.
label-ra2-movie-yr-allied-ending = YR Allied Victory Ending
label-ra2-movie-yr-allied-ending-desc = Yuri's Revenge Allied campaign finale cinematic.
label-ra2-movie-yr-allied-radar = YR Allied Mission { $mission } Radar ({ $part })
label-ra2-movie-yr-allied-radar-desc = In-mission sidebar radar video transmission for Yuri's Revenge Allied Mission { $mission }.
label-ra2-movie-yr-soviet-briefing = YR Soviet Mission { $mission } Briefing
label-ra2-movie-yr-soviet-briefing-desc = Fullscreen Yuri's Revenge Soviet campaign briefing for Mission { $mission }.
label-ra2-movie-yr-soviet-scene = YR Soviet Mission { $mission } Cutscene ({ $part })
label-ra2-movie-yr-soviet-scene-desc = Fullscreen Yuri's Revenge Soviet campaign cinematic transition.
label-ra2-movie-yr-soviet-ending = YR Soviet Victory Ending
label-ra2-movie-yr-soviet-ending-desc = Yuri's Revenge Soviet campaign finale cinematic.
label-ra2-movie-yr-soviet-radar = YR Soviet Mission { $mission } Radar ({ $part })
label-ra2-movie-yr-soviet-radar-desc = In-mission sidebar radar video transmission for Yuri's Revenge Soviet Mission { $mission }.
label-ra2-movie-allied-title = Allied Campaign Movies
label-ra2-movie-allied-desc = Allied briefings, mission transitions, and victory cinematics featuring General Carville, Agent Tanya, Lt. Eva, and Professor Einstein.
label-ra2-movie-soviet-title = Soviet Campaign Movies
label-ra2-movie-soviet-desc = Soviet briefings, mission transitions, and victory cinematics featuring Premier Romanov, Lt. Zofia, General Vladimir, and Yuri.
label-ra2-movie-yr-title = Yuri's Revenge Movies
label-ra2-movie-yr-desc = Expansion intro and campaign briefings for Yuri's Revenge.
label-ra2-movie-source-archive = Source: { $archive } ({ $file })
label-ra2-movie-source-missing = Retail archive not found: { $archive }
label-ra2-movie-source-playable = Mounted video: { $file }
label-ra2-movie-specs-bink-audio = { $width }x{ $height } • { $fps } fps • { $duration } • { $rate } Hz { $channels }
label-ra2-movie-specs-bink-silent = { $width }x{ $height } • { $fps } fps • { $duration } • Silent
label-ra2-movie-channels-stereo = Stereo
label-ra2-movie-channels-mono = Mono
label-ra2-movie-status-ready = Native Bink playback ready. Click Play, Fullscreen, or double-click a movie to watch (Esc or Space to stop).
label-ra2-movie-status-loading = Loading video and decoding audio track...
label-ra2-movie-status-archive-missing = Archive { $archive } was not found in your Red Alert 2 installation. Use Extras > Manage Content to configure retail files.
