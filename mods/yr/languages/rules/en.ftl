## Lobby & World
checkbox-superweapons =
    .label = Superweapons
    .description = Allow building Weather Controller, Chronosphere, Iron Curtain, Nuclear Missile Silo, Psychic Dominator, and Genetic Mutator

dropdown-game-mode =
    .label = Game Mode
    .description = Select classic Yuri's Revenge skirmish rules

## Factions
faction-yuri =
    .name = Yuri
    .description =
        Yuri: Psychic Empire
        Special Units: Initiate, Brute, Virus, Yuri Clone,
        Yuri Prime, Lasher Tank, Gatling Tank, Chaos Drone,
        Magnetron, Mastermind, Floating Disc, Boomer Submarine
        Special Buildings: Bio Reactor, Grinder, Slave Miner,
        Gatling Cannon, Psychic Tower, Genetic Mutator, Psychic Dominator

## Yuri Infantry
actor-init =
    .name = Initiate
    .description =
        Psychic infantry armed with pyrokinetic energy bolts.
        Can garrison civilian structures and Bio Reactors.
          Strong vs Infantry, Buildings
          Weak vs Vehicles, Aircraft

actor-yengineer =
    .name = Yuri Engineer
    .description =
        Infiltrates and captures enemy structures, repairs
        friendly buildings, and disarms Crazy Ivan bombs.
          Unarmed

actor-brute =
    .name = Brute
    .description =
        Genetically mutated super-soldier with immense strength.
        Immune to crushing and psychic mind control.
          Strong vs Vehicles, Buildings
          Weak vs Infantry, Aircraft

actor-virus =
    .name = Virus
    .description =
        Long-range biological sniper. Slain infantry rupture into
        a lingering toxic gas cloud that poisons nearby troops.
          Strong vs Infantry
          Weak vs Vehicles, Aircraft

actor-viruscloud =
    .name = Virus Cloud

actor-yuriclone =
    .name = Yuri Clone
    .description =
        Psychic trooper capable of mind-controlling enemy ground units.
        Deploy to unleash a close-range psychic blast against infantry.
          Strong vs Vehicles, Infantry
          Weak vs Aircraft, Dogs, Robot Tanks, Terror Drones

actor-yuripr =
    .name = Yuri Prime
    .description =
        Supreme psychic commando. Can mind-control enemy vehicles,
        infantry, and even structures from extreme range. Amphibious.
        Maximum 1 can be trained.
          Strong vs Infantry, Vehicles, Buildings
          Weak vs Aircraft, Dogs

actor-slav =
    .name = Slave

## Yuri Vehicles & Aircraft
actor-pcv =
    .name = Yuri Mobile Construction Vehicle
    .description =
        Deploys into a Yuri Construction Yard.
          Unarmed

actor-smin =
    .name = Slave Miner
    .description =
        Mobile ore refinery that deploys near resource fields and
        releases five Slaves to harvest Ore and Gems. Armed with a
        heavy defensive machine gun.
          Strong vs Infantry

actor-ltnk =
    .name = Lasher Light Tank
    .description =
        Fast, inexpensive main battle tank built for armored skirmishes.
          Strong vs Vehicles
          Weak vs Infantry, Aircraft

actor-ytnk =
    .name = Gatling Tank
    .description =
        Rapid-fire twin-barrel gatling vehicle whose fire rate
        accelerates across three speed stages during sustained fire.
          Strong vs Infantry, Aircraft
          Weak vs Heavy Armor

actor-caos =
    .name = Chaos Drone
    .description =
        Unmanned drone that releases hallucinogenic gas, driving
        nearby enemy troops and vehicles berserk so they attack
        their own allies. Immune to mind control.
          Strong vs Grouped Ground Forces
          Weak vs Aircraft, Long-Range Armor

actor-tele =
    .name = Magnetron
    .description =
        Long-range magnetic artillery. Pulverizes buildings with
        magnetic waves and levitates enemy vehicles through the air
        before dropping them for heavy impact damage.
          Strong vs Vehicles, Buildings
          Weak vs Infantry, Aircraft

actor-mind =
    .name = Mastermind
    .description =
        Heavy psychic command vehicle able to mind-control up to
        three enemy units safely; controlling four or more causes
        psychic overload damage over time.
          Strong vs Vehicles, Infantry
          Weak vs Aircraft, Dogs, Long-Range Artillery

actor-disk =
    .name = Floating Disc
    .description =
        Hovering psychic saucer armed with a heavy laser beam.
        Hovering over enemy structures drains their power, steals
        refinery credits, or disables base defenses.
          Strong vs Buildings, Armor, Aircraft
          Weak vs Anti-Air Flak and Rockets

## Yuri Naval
actor-bsub =
    .name = Boomer
    .description =
        Submerged ballistic missile submarine armed with dual
        anti-ship torpedoes and twin long-range surface cruise missiles.
          Strong vs Ships, Coastal Buildings
          Weak vs Anti-Submarine Units, Aircraft

actor-yhvr =
    .name = Yuri Amphibious Transport
    .description =
        Amphibious hovercraft capable of carrying infantry and
        vehicles across land and water.
          Unarmed

## Yuri Structures
actor-yacnst =
    .name = Yuri Construction Yard
    .description =
        Central Yuri command structure that constructs all base
        buildings and defenses. Can pack back into a Yuri MCV.

actor-yapowr =
    .name = Bio Reactor
    .description =
        Generates base power (+150). Garrison up to 5 infantry
        inside to boost output by +100 power per occupant (up to +650).

actor-yabrck =
    .name = Yuri Barracks
    .description =
        Trains Yuri infantry and psychic specialists.

actor-yarefn =
    .name = Deployed Slave Miner
    .description =
        Mobile Slave Miner deployed to refine ore harvested by
        its five Slaves. Can pack back up to relocate.

actor-yaweap =
    .name = Yuri War Factory
    .description =
        Constructs Yuri armored vehicles, Slave Miners, and Floating Discs.

actor-yayard =
    .name = Yuri Submarine Pen
    .description =
        Constructs and repairs Yuri naval vessels including
        Boomer Submarines and Amphibious Transports.

actor-yagrnd =
    .name = Grinder
    .description =
        Recycles friendly or mind-controlled infantry and vehicles
        for a full 100% credit refund of their build cost.

actor-napsis-yr =
    .name = Psychic Radar
    .description =
        Provides tactical minimap radar and grants the Psychic
        Reveal support power to uncover fog of war.

actor-yatech =
    .name = Yuri Battle Lab
    .description =
        Unlocks advanced Yuri units, Yuri Prime, and superweapons.
        Grants the Force Shield support power.

actor-naclon-yr =
    .name = Cloning Vats
    .description =
        Automatically creates a free duplicate of every Yuri
        infantry unit trained at your Barracks. Maximum 1.

actor-gafwll =
    .name = Citadel Wall
    .description =
        Reinforced psychic-alloy wall that blocks enemy movement
        and small-arms fire.

actor-natbnk =
    .name = Tank Bunker
    .description =
        Fortified armored bunker that shelters a friendly vehicle,
        boosting its survivability while letting it fire out.

actor-yaggun =
    .name = Gatling Cannon
    .description =
        Base defense armed with accelerating twin gatling barrels.
        Effective against both ground and air targets.
          Strong vs Infantry, Aircraft
          Weak vs Heavy Armor, Artillery

actor-yapsyt =
    .name = Psychic Tower
    .description =
        Base defense that automatically mind-controls up to three
        enemy ground units entering its range.
          Strong vs Vehicles, Infantry
          Weak vs Aircraft, Artillery, Dogs

actor-yagntc =
    .name = Genetic Mutator
    .description =
        Yuri tactical superweapon. Instantly mutates all infantry
        in the target area into Brutes loyal to Yuri.
        Requires power. Maximum 1.

actor-yappet =
    .name = Psychic Dominator
    .description =
        Yuri ultimate superweapon. Unleashes a devastating psychic
        blast that permanently mind-controls surviving enemy units
        in the impact zone. Requires power. Maximum 1.

## New Allied Units & Structures
actor-ggi =
    .name = Guardian GI
    .description =
        Heavy anti-armor and anti-air infantry. Fires a light
        machine gun while mobile; deploy to fire long-range
        anti-tank and anti-aircraft missiles. Immune to crushing
        when deployed.
          Strong vs Vehicles, Aircraft
          Weak vs Infantry, Snipers

actor-robo =
    .name = Robot Tank
    .description =
        Remote-controlled hover tank immune to psychic mind control
        and capable of crossing water. Requires a powered Robot
        Control Center to remain operational.
          Strong vs Vehicles, Psychic Units
          Weak vs Aircraft, Power Outages

actor-garobo =
    .name = Robot Control Center
    .description =
        Remote telemetry relay required to build and operate
        Allied Robot Tanks. If destroyed or low on power, all
        Robot Tanks go offline.

actor-bfrt =
    .name = Battle Fortress
    .description =
        Colossal armored personnel carrier capable of crushing
        enemy vehicles and walls. Holds up to 5 infantry who can
        fire their weapons from inside while moving.
          Strong vs Infantry, Vehicles, Walls
          Weak vs Aircraft, Prism/Artillery Fire

actor-tany =
    .name = Tanya
    .description =
        Elite Allied hero armed with rapid dual pistols and C4
        charges against structures, ships, and vehicles. Amphibious,
        self-healing, and immune to mind control and crushing.
        Maximum 1 can be trained.
          Strong vs Infantry, Buildings, Ships, Vehicles
          Weak vs Aircraft, Dogs, Snipers

actor-ghost =
    .name = Navy SEAL
    .description =
        Amphibious Allied commando armed with an MP5 submachine
        gun and C4 charges against structures and naval vessels.
          Strong vs Infantry, Buildings, Ships
          Weak vs Vehicles, Aircraft
        Special Ability: Destroy Buildings & Ships with C4

## New Soviet Units & Structures
actor-boris =
    .name = Boris
    .description =
        Elite Soviet hero armed with a heavy AKM rifle against
        infantry and vehicles, and a laser designator that calls
        in MiG airstrikes on structures. Immune to mind control.
        Maximum 1 can be trained.
          Strong vs Infantry, Vehicles, Buildings
          Weak vs Aircraft, Dogs, Snipers

actor-bpln =
    .name = MiG

actor-spyp =
    .name = Spy Plane

actor-schp =
    .name = Siege Chopper
    .description =
        Versatile Soviet gunship armed with heavy machine guns in
        flight. Deploy onto flat ground to transform into a
        long-range 160mm siege artillery cannon.
          Strong vs Infantry (air), Buildings & Armor (deployed)
          Weak vs Anti-Air (air), Close Assault (deployed)

actor-nabnkr =
    .name = Battle Bunker
    .description =
        Reinforced concrete bunker that can be garrisoned by up to
        5 basic infantry for heavily fortified base defense.

actor-naindp =
    .name = Industrial Plant
    .description =
        Advanced manufacturing facility that reduces the build cost
        of all Soviet vehicles and naval units by 25%. Maximum 1.

## New Tech Buildings & Theater Units
actor-caslab =
    .name = Tech Secret Lab

actor-camach =
    .name = Tech Machine Shop

actor-capowr =
    .name = Tech Power Plant

actor-lunr =
    .name = Lunar Infantry
    .description =
        Jump-jet cosmonaut armed with a lunar laser rifle,
        specially equipped for low-gravity lunar combat.
          Strong vs Infantry, Light Armor
          Weak vs Anti-Air

## Support Powers
support-power-force-shield =
    .name = Force Shield
    .description = Makes friendly structures in the target area temporarily invulnerable to damage at the cost of a brief base power blackout.

support-power-genetic-mutator =
    .name = Genetic Mutator
    .description = Mutates all infantry in the target area into Brutes under your command.

support-power-psychic-dominator =
    .name = Psychic Dominator
    .description = Unleashes a devastating psychic shockwave that damages structures and permanently mind-controls enemy units in the blast radius.

support-power-psychic-reveal =
    .name = Psychic Reveal
    .description = Temporarily clears the shroud and reveals enemy activity in the target area.

support-power-spy-plane =
    .name = Spy Plane
    .description = Dispatches a high-speed reconnaissance plane to reveal a swath of enemy territory.

support-power-yuri-paratroopers =
    .name = Yuri Paratroopers
    .description = Drops a squad of Yuri Initiates onto the target location.

## Yuri's Revenge World Actors, Landmarks, Vehicles & Wildlife
actor-lunrk1 =
    .name = Lunar Rock

actor-lunrk2 =
    .name = Lunar Rock

actor-lunrk3 =
    .name = Lunar Rock

actor-lunrk4 =
    .name = Lunar Rock

actor-lunrk5 =
    .name = Lunar Rock

actor-lunrk6 =
    .name = Lunar Rock

actor-cabarr01 =
    .name = Concrete Barricade

actor-cabarr02 =
    .name = Concrete Barricade

actor-cabunk03 =
    .name = Concrete Bunker

actor-cabunk04 =
    .name = Concrete Bunker

actor-camorr01 =
    .name = Casablanca Building

actor-camorr02 =
    .name = Casablanca Building

actor-camorr03 =
    .name = Casablanca Building

actor-camorr04 =
    .name = Casablanca Tower

actor-camorr05 =
    .name = Rick's Cafe

actor-camorr06 =
    .name = Casablanca Cafe

actor-camorr07 =
    .name = Casablanca Building

actor-camorr08 =
    .name = Casablanca Building

actor-camorr09 =
    .name = Casablanca Building

actor-camorr10 =
    .name = Casablanca Minaret

actor-cala01 =
    .name = Produce Market

actor-cala02 =
    .name = Los Angeles Building

actor-cala03 =
    .name = Hollywood Sign

actor-cala04 =
    .name = Hollywood Bowl

actor-cala05 =
    .name = LAX Theme Building

actor-cala06 =
    .name = Airport Control Tower

actor-cala07 =
    .name = Movie Theater

actor-cala08 =
    .name = Car Dealership

actor-cala09 =
    .name = Drive-In Diner

actor-cala10 =
    .name = Hollywood Billboard

actor-cala11 =
    .name = Hollywood Bowl Seating

actor-cala12 =
    .name = Hollywood Bowl Seating

actor-cala13 =
    .name = Hollywood Sign

actor-cala14 =
    .name = Strip Mall

actor-cala15 =
    .name = Strip Mall

actor-calond01 =
    .name = Victorian Townhouse

actor-calond02 =
    .name = Victorian Townhouse

actor-calond03 =
    .name = London Pub

actor-calond04 =
    .name = Houses of Parliament

actor-calond05 =
    .name = Big Ben

actor-calond06 =
    .name = Tower of London

actor-caegyp01 =
    .name = Great Pyramid

actor-caegyp02 =
    .name = Small Pyramid

actor-caegyp03 =
    .name = Great Sphinx

actor-caegyp04 =
    .name = Great Pyramid

actor-caegyp05 =
    .name = Great Pyramid

actor-caegyp06 =
    .name = Pyramid Mound

actor-casanf01 =
    .name = Victorian House

actor-casanf02 =
    .name = Victorian House

actor-casanf03 =
    .name = Victorian House

actor-casanf04 =
    .name = Golden Gate Bridge

actor-casanf05 =
    .name = Alcatraz Prison

actor-casanf06 =
    .name = Victorian House

actor-casanf07 =
    .name = Victorian House

actor-casanf08 =
    .name = Victorian House

actor-casanf09 =
    .name = Golden Gate Bridge

actor-casanf10 =
    .name = Golden Gate Bridge

actor-casanf11 =
    .name = Golden Gate Bridge

actor-casanf12 =
    .name = Golden Gate Bridge

actor-casanf13 =
    .name = Golden Gate Bridge

actor-casanf14 =
    .name = Golden Gate Bridge

actor-casanf15 =
    .name = Alcatraz Water Tower

actor-casanf16 =
    .name = Alcatraz Lighthouse

actor-casanf17 =
    .name = San Francisco Building

actor-casanf18 =
    .name = San Francisco Building

actor-caseat01 =
    .name = Space Needle

actor-caseat02 =
    .name = Software Campus

actor-casydn01 =
    .name = Sydney Building

actor-casydn02 =
    .name = Kangaroo Burger

actor-casydn03 =
    .name = Sydney Opera House

actor-caurb01 =
    .name = Telephone Booth

actor-caurb02 =
    .name = Fire Hydrant

actor-caurb03 =
    .name = Hollywood Spotlight

actor-capark04 =
    .name = Park Bench

actor-capark05 =
    .name = Park Bench

actor-capark06 =
    .name = Park Bench

actor-casin03e =
    .name = Roadblock Sign

actor-casin03s =
    .name = Roadblock Sign

actor-camsc12a =
    .name = Target Bullseye

actor-caeast01 =
    .name = Easter Island Statue

actor-caeast02 =
    .name = Yuri Bust

actor-catran01 =
    .name = Transylvania Crypt

actor-catran02 =
    .name = Transylvania Crypt

actor-catran03 =
    .name = Transylvania Fortress

actor-camoon01 =
    .name = Lunar Launch Pad

actor-catime01 =
    .name = Time Machine

actor-catime02 =
    .name = Time Machine

actor-yapppt =
    .name = Incomplete Psychic Dominator

actor-yacomd =
    .name = Yuri Command Center

actor-yarock =
    .name = Rocket Launch Pad

actor-jeep =
    .name = Civilian Jeep

actor-bcab =
    .name = London Black Cab

actor-ycab =
    .name = Yellow Cab

actor-ddbx =
    .name = Double-Decker Bus

actor-ambu =
    .name = Ambulance

actor-ftrk =
    .name = Fire Truck

actor-civp =
    .name = Civilian Plane

actor-doly =
    .name = Camera Dolly

actor-cblc =
    .name = Cable Car

actor-caml =
    .name = Camel

actor-dnoa =
    .name = Tyrannosaurus Rex

actor-dnob =
    .name = Brontosaurus

actor-stln =
    .name = Sammy Stallion

actor-clnt =
    .name = Flint Westwood

actor-arnd =
    .name = Arnie Frankenfurter

actor-eins =
    .name = Professor Einstein

actor-rmnv =
    .name = Premier Romanov

actor-mumy =
    .name = Mummy

actor-wwlf =
    .name = Werewolf

actor-calunr01 =
    .name = Lunar Lander

actor-calunr02 =
    .name = Lunar Flag

## Retail Top-Left Announcements
notification-genetic-mutator-detected = Warning: Genetic Mutator detected.
notification-genetic-mutator-ready = Genetic Mutator ready.
notification-genetic-mutator-activated = Genetic Mutator activated.
notification-psychic-dominator-detected = Warning: Psychic Dominator detected.
notification-psychic-dominator-ready = Psychic Dominator ready.
notification-psychic-dominator-activated = Warning: Psychic Dominator activated.
