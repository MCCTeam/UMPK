# Vanilla movement recordings

Each `<version>.movement.tsv.gz` file holds the movement of a player that vanilla's own classes simulated. `VanillaMovementTests` replays the same keys through `PlayerPhysics` and compares position, velocity, fall distance, ground, swim and landing state after every tick.

## How a recording is made

`Sim.java` starts the official server of the version in a flat world, then ticks a `Player` subclass through the scenarios in `movement.txt`. The subclass does what `LocalPlayer` does with its keys (input vector, sneaking, sprinting, sinking in water, creative flight, gliding) and leaves all movement to the vanilla classes. No client, account or network connection takes part.

Compile and run `Sim.java` with Java 25 and the version's own libraries: unpack the `META-INF/versions` and `META-INF/libraries` jars from the official `server.jar`, put them on the class path, and pass the scenario file and the output file. Run it in an empty directory that holds an accepted `eula.txt` and a `server.properties` with a free local port. Then compress the output with `gzip -n`.

## File format

Fields are separated by tabs.

| Line | Fields |
|---|---|
| `block` | state, friction, speed factor, jump factor, flags, collision boxes, and the X, Y and Z planes of the collision shape |
| `scenario` | name |
| `fill`, `start`, `fly`, `velocity`, `attribute`, `effect`, `glide`, `look` | the setup of the scenario, as in `movement.txt` |
| `use` | item, its speed multiplier, whether it allows a sprint; `-` ends the use |
| `tick` | keys, position, velocity, fall distance, on ground, swimming, fall distance at landing |

Keys are `W` `S` `A` `D`, `J` for jump, `P` for sprint, `N` for sneak and `-` for none.
