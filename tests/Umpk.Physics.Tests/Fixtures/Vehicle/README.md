# Vanilla vehicle recordings

Each `<version>.boat.tsv.gz` file holds boats, and each `<version>.mount.tsv.gz` file holds saddled animals, that the original client's own classes moved with the local player on them. `VanillaBoatTests` and `VanillaMountTests` replay the same keys through `BoatPhysics` and `MountPhysics` and compare every tick.

## How a recording is made

`record.py` takes the official client and server jars of a version, checks their hashes and compiles a small client world against them. `VehicleWorldSource.java` generates that world: a `Level` whose blocks come from the scenario, and a local player. `VehicleRecorder.java` then ticks the vehicle through the scenarios of `boat.txt` or `mount.txt`. All movement stays in the vanilla classes. A world query without an answer fails the run. No server, account or network connection takes part.

The recorder writes the rider's input itself, by the rules of `KeyboardInput` and `LocalPlayer`. The player ticks after its vehicle, so the keys of a tick act in the next one.

```bash
python3 tests/Umpk.Physics.Tests/Fixtures/Vehicle/record.py --official "$MINECRAFT_OFFICIAL_ROOT" --work <new-directory-outside-the-repository> --script tests/Umpk.Physics.Tests/Fixtures/Vehicle/boat.txt --versions 1.14.4 26.4.1
```

The recordings start at 1.14.4, the first release with published names.

## File format

Fields are separated by tabs.

| Line | Fields |
|---|---|
| `block` | state, friction, speed factor, jump factor, flags, collision boxes |
| `scenario` | name |
| `fill`, `velocity` | the setup of the scenario, as in the script |
| `boat` | position, yaw, number of riders |
| `event` | the id of an entity event for the boat: 71 pulls it down, 72 throws it up |
| `mount` | type, position, yaw, movement speed, jump strength, width, height |
| `look`, `jump`, `stand`, `boost` | the player's yaw, the charge of a released jump, whether the server lets the horse stand on its hind legs, the length of a pig's boost |
| `tick` of a boat | keys, position, velocity, yaw, turn of this tick, on ground, status, paddles, yaw of the rider, position of the rider |
| `sprint`, `dash`, `sit` | whether the player sprints, whether the server reports a dash, whether the camel sits and since how many ticks |
| `rider` | another player behind the others |
| `tick` of an animal | keys, position, velocity, yaw, on ground, standing on its hind legs, the tick of a camel's last change of pose, the ticks until the next dash, whether a strider is cold, position of each rider; `-` where the animal has no such state |

Keys are `W` `S` `A` `D` `J` and `-` for none. `J` is the jump key of a happy ghast. The game time of a recording starts at 1000.
