# Juno Bridge

A mod for [Juno: New Origins](https://www.simplerockets.com) that lets your own program fly the rocket.
Each physics step, the mod sends the vehicle's state over UDP and applies the commands you send back.
Guidance, logging and any dashboard stay in your code. The mod does not decide the flight.

The protocol is **JC2P v14**, on UDP port **47700**. Windows and macOS.
The latest build is on the [releases page](https://github.com/FelipeStipp0/JunoBridge/releases/latest).
Field-by-field tables are in [`docs/BRIDGE.md`](docs/BRIDGE.md) and in the PDF shipped with the release.

The mod is **JunoBridge** on the mods screen, loaded from `JunoBridge.sr2-mod`. Packet names such as `Estado` and `Comando` are Portuguese and are part of the API.

## What it sends and what it accepts

Every physics step you get the orbital state, attitude, angular rate, altitudes, apsides, inclination, mass, thrust, air density, gravity, latitude and longitude, RCS, drag and time warp. Engines and tanks are sent when the set changes, and again every 25 steps: thrust, gimbal, mass flow, fuel source, and propellant mass and capacity. The craft XML and the planet map come gzip-compressed, in chunks, when you ask for them.

You can set pitch, yaw, roll and throttle, limit each engine, stage, activate a part by id, fire RCS as a translation or nozzle by nozzle, change time warp and the camera, set the physics distance, toggle action groups, and send a flight-termination command.

If your program goes quiet, the mod releases attitude and engine limits after 8 physics steps (about 160 ms) and cuts the throttle after 3 seconds. A late packet never takes control back. The mod is about 30 KB. Your side needs a UDP socket and nothing else.

## How a flight is connected

![The game holds the vehicle and Juno Bridge. Your program sends Ola, Comando and Mensagem, and receives Estado, Motores, Tanques and Arquivo.](docs/juno-bridge-flow.png)

1. Send **Ola** to `127.0.0.1:47700`.
2. The mod streams **Estado** every physics step to the address that spoke last.
3. Answer with **Comando**. The newest packet is applied every step until another one arrives.
4. Stop sending and the vehicle goes back to the game.

## Install

1. Download the build for your OS from the [latest release](https://github.com/FelipeStipp0/JunoBridge/releases/latest).
2. Name the file `JunoBridge.sr2-mod` and put it in the mods folder.

   | OS | Mods folder |
   |---|---|
   | Windows | `%USERPROFILE%\AppData\LocalLow\Jundroo\SimpleRockets 2\Mods` |
   | macOS | `~/Library/Application Support/com.jundroo.SimpleRockets2/Mods` |

3. Enable **JunoBridge** on the mods screen and restart when the game asks.
   Coming from 1.1 or earlier, delete `JunoControl2Ponte.sr2-mod` from the mods folder. The old `config.json` is copied to the new folder on first launch.
4. In flight, open the dev console and run `jc_bridge`. It prints the port, the networks that are accepted, and the connected program.

## Configuration

On first launch the mod writes `(game data)/UserData/JunoBridge/config.json`:

```json
{
  "networks": []
}
```

| Source | Accepted |
|---|---|
| This machine (`127.0.0.0/8`) | always |
| Tailscale (`100.64.0.0/10`) | always |
| An entry in `networks`, for example `"192.168.1.0/24"` | when listed |

A file that still says `redes` is read when `networks` is missing or empty. Anything else is dropped before the header is read. A second game on the same machine needs its own port: start it with `-jc2port 47701`. The old flag `-jc2porta` still works.

## Example

This uses the codec in [`docs/examples/jc2p.py`](docs/examples/jc2p.py). It reads the state and sets full throttle, and leaves every other control alone.

```python
import socket
import jc2p

bridge = ("127.0.0.1", jc2p.PORTA)
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.settimeout(1.0)
s.sendto(jc2p.ola(), bridge)

while True:
    packet = jc2p.decodificar(s.recvfrom(65535)[0])
    if not packet:
        continue
    version, kind, data = packet
    if kind == jc2p.ESTADO:
        print(f"alt {data['AltitudeMar']:8.0f} m   ap {data['Apoastro']:9.0f} m   thr {data['Throttle']:.2f}")
        s.sendto(jc2p.comando(data["Seq"], flags=jc2p.THROTTLE, throttle=1.0), bridge)
```

[`docs/examples/client.py`](docs/examples/client.py) only listens. It reconnects and reassembles files:

```bash
python3 docs/examples/client.py --host 127.0.0.1 --porta 47700
```

The mod replies to the last address that sent a valid packet. Two programs on the same port take turns stealing the stream.

## Protocol

Every packet starts with 6 bytes: magic `u32 0x5032434A` (`JC2P`), version `u8` (7 to 14), type `u8`.
Little-endian. Strings use the .NET `BinaryWriter` form: a 7-bit length prefix, then UTF-8.
The mod answers in the version of the last packet it got, so an older program keeps working.

The type on the wire is a number. `jc2p.py` gives that number two names, and both work. `jc2p.HELLO` and `jc2p.OLA` are both `1`. `jc2p.hello()` and `jc2p.ola()` build the same packet. A decoded state keeps `Apoastro` and also sets `Apoapsis` to the same value. The full list of field aliases is `jc2p.ALIASES`. The C# code and an older program keep using the Portuguese name. The bytes do not change.

| Type | Either name | Meaning | When |
|:-:|---|---|---|
| 1 | `Ola`, `Hello` | hello | you send it to connect; repeat every 1 s while no state arrives |
| 2 | `Estado`, `State` | vehicle state | the bridge sends it every physics step |
| 3 | `Motores`, `Engines` | engines | when the engine set changes, and every 25 steps |
| 4 | `Comando`, `Command` | command | you send it; the newest one wins |
| 5 | `Mensagem`, `Message` | text | both directions: notices, requests and replies |
| 6 | `Arquivo`, `File` | file chunk | craft XML, masses, RCS, planet map, gzip, 1100-byte chunks |
| 7 | `Tanques`, `Tanks` | fuel sources | right after each engines packet, from version 10 |

Command flags, either name: `Atitude` or `Attitude` 1, `Throttle` 2, `Destruir` or `Destroy` 4 (cut the engines and destroy the vehicle), `Rcs` 8, `RcsDesligar` or `RcsOff` 16, `RcsIndividual` 32.

State flags: `Pausado` or `Paused` 1, `Acelerado` or `Warped` 2, `NoSolo` or `OnGround` 4, `ComandoExterno` or `ExternalCommand` 8.

Two frames. **Orbital** is planet-centered, non-rotating, pole on +Z, right-handed: position, velocity and attitude. **Body** is the center of mass, +X right, +Y up, +Z nose: engine positions and angular rate.

In the game console, `jc_info` prints every field the bridge can send, under the name that works. A connected program gets the same list by sending a `Mensagem` of type `Pedido` (1) with the text `info`. The bridge answers with a `Mensagem` of type `Resposta` (2).

Units and the version each field was added in are in [`docs/BRIDGE.md`](docs/BRIDGE.md).

## When you stop sending

| Situation | What the mod does |
|---|---|
| No new command for 8 physics steps | releases attitude, translation, RCS and engine limits |
| Throttle is yours and 3 s pass with no command | throttle to 0 |
| Command with no flags and no limits | hands the vehicle back, engine cut |
| Command numbered at or below the last released state | ignored |
| Command numbered 0 | does not take control; camera and physics distance still apply |
| First command that takes a vehicle | stops its Vizzy programs and unlocks the navball heading lock |

## Console

| Command | Effect |
|---|---|
| `jc_bridge` | port, accepted networks, connected program, last packet, command delay |
| `jc_info` | every field the bridge sends, under the name the code uses |
| `jc_orbit KM INC` | asks your program for `orbit KM INC` |
| `jc_orbit_south KM INC` | asks for `orbit_south KM INC` |
| `jc_abort` | asks for `abort` |
| `jc_diag` | asks for `diag` |
| `jc_maxq KPA` | asks for `maxq KPA` |
| `jc_maxg G` | asks for `maxg G` |
| `jc_rate DEG_S` | asks for `rate DEG_S` |

These go out as Mensagem packets. Your program decides what they mean.

## Build and tests

Building needs Unity **2022.3.62f3** with the SR2 ModTools imported. The macOS build also needs the Mac Build Support module.

Copy `Assets/JunoBridge.asmdef`, `Assets/Scripts` and `Assets/Editor/Build` into the Unity project, then:

```bash
Unity -batchmode -nographics -projectPath <project> \
      -executeMethod JunoBridge.Build.BuildCli.Build \
      -modOut <out>/JunoBridge.sr2-mod -modPlatform Windows -logFile build.log
```

The Python codec is checked byte for byte against `Pacotes.cs`, both directions, versions 7 to 14:

```bash
python3 -m unittest discover -s tests -v
```

```
Assets/Scripts/Mod.cs         mod entry and console commands
Assets/Scripts/Bridge/         socket, step loop, cameras, RCS, game settings
Assets/Scripts/Protocolo/     JC2P packets
Assets/Editor/Build/          headless build
docs/BRIDGE.md                full protocol
docs/examples/                Python codec and client
tests/                        codec tests against the C# packets
Release/                      prebuilt mods and the documentation PDF
```
