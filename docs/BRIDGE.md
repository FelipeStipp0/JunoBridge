# Juno Bridge

Juno: New Origins (SimpleRockets 2) mod (Unity 2022.3.62f3, SR2 ModTools) that connects a flight to an external
controller over UDP. The mod name in the game is **JunoBridge**.
Protocol: **JC2P version 14**, port **47700**.

Protocol source of truth: `Assets/Scripts/Protocol/Pacotes.cs`. Field and type names below are the identifiers used
in the code (Portuguese); each table explains them in English.

## 1. What the bridge does

On every physics step of the flight scene:

1. reads the received packets (Ola, Comando, Mensagem);
2. sends the vehicle's pending files (craft XML, masses, RCS, planet map...);
3. sends Motores and Tanques when the engine set changes, and at the configured physics-step interval;
4. applies the last received Comando to the player vehicle's controls;
5. publishes the vehicle Estado at the configured physics-step interval.

Outside the physics step (every frame): camera switching, physics distance, camera shake and batch part activation.

## 2. What the bridge does not do

- It makes no flight decisions. No guidance, autopilot, launch sequence or FTS of its own: it applies what the
  controller sends and releases the controls when the controller stops sending.
- It does not start a controller or any other program: the controller is started by its user.
- It writes nothing to the game's `Settings.xml` and does not install itself.
- It serves one controller at a time: it answers only the address of the last valid packet received.

## 3. Install and enable

Release files (one per platform; SR2 mods are platform specific):

| OS | Files |
|---|---|
| Windows | `Release/Windows/JunoBridge.sr2-mod`, `JunoBridge.sr2-mod-info` |
| macOS | `Release/macOS/JunoBridge.sr2-mod`, `JunoBridge.sr2-mod-info` |

Game mods folder:

| OS | Folder |
|---|---|
| Windows | `%USERPROFILE%\AppData\LocalLow\Jundroo\SimpleRockets 2\Mods` |
| macOS | `~/Library/Application Support/com.jundroo.SimpleRockets2/Mods` |

1. Close the game.
2. Copy both files for your OS into the mods folder.
3. Open the game, enable **JunoBridge** in the mods screen and restart when asked.
4. In the game console, `jc_bridge` shows the port, the accepted sources and the connected controller.
5. Upgrading from 1.1 or earlier (mod `JunoControl2Ponte`): delete `JunoControl2Ponte.sr2-mod` and
   `JunoControl2Ponte.sr2-mod-info` from the mods folder.

## 4. Configuration

File: `(game data)/UserData/JunoBridge/config.json`

| OS | Full path |
|---|---|
| Windows | `%USERPROFILE%\AppData\LocalLow\Jundroo\SimpleRockets 2\UserData\JunoBridge\config.json` |
| macOS | `~/Library/Application Support/com.jundroo.SimpleRockets2/UserData/JunoBridge/config.json` |

- Releases up to 1.1 used `UserData/JunoControl2Ponte/config.json`. If the new file does not exist and the old one
  does, the bridge copies it on load.
- Read once, when the mod loads. Changes apply the next time the game starts.
- Missing file: the bridge uses the default and writes the file with it, as a template.
- Unreadable file: the bridge uses the default, writes the cause to `Player.log` and shows it in the first flight
  scene. `jc_bridge` shows the cause as well.
- Fields:

| Field | Type | Default | Use |
|---|---|---|---|
| `networks` | list of `"a.b.c.d/n"` strings | `[]` | IPv4 networks the bridge accepts packets from, in addition to loopback and Tailscale |
| `stateUpdateIntervalSteps` | integer | `1` | Physics steps between Estado sends (default preserves the original per-step behavior) |
| `engineUpdateIntervalSteps` | integer | `10` | Physics steps between Motores and Tanques sends; engine set changes still trigger an immediate send |
| `massUpdateIntervalSteps` | integer | `10` | Physics steps between masses file submissions |
| `rcsUpdateIntervalSteps` | integer | `10` | Physics steps between RCS file submissions |
| `warpStateUpdateIntervalFrames` | integer | `1` | Rendered frames between Estado sends in on-rails warp |
| `pausedStateUpdateIntervalSeconds` | positive number | `0.5` | Real seconds between Estado sends while paused |

Integer intervals are clamped to at least 1. Invalid non-positive or non-finite pause intervals use the default. Missing keys use their defaults. Existing readable configuration files with missing or invalid settings are rewritten with the complete normalized configuration; valid supported values and the legacy network fallback are preserved. The previous file is kept as `config.json.bak` when migration succeeds. Unknown keys are not included in the rewritten file. A failed migration write keeps the loaded settings in memory and reports a warning. At 50 physics steps/s, 10 steps means 5 Hz. File intervals schedule files for the existing chunk queue, not guaranteed delivery times. Increasing rates may overload that queue or the network.

**Controller compatibility:** the default `stateUpdateIntervalSteps` is 1, preserving the original per-step state publication. The command watchdog remains 8 physics steps. Controllers that only send commands in response to Estado should retain the default; larger intervals may degrade closed-loop control and intervals exceeding the watchdog can cause control release unless independent command heartbeats are sent sufficiently often. Existing explicit values are preserved during migration: users who already saved a larger state interval must edit it to 1 and restart the game if their controller requires per-step updates. The receive and command-application loops are not throttled by telemetry settings.

The old key `redes` is still read when `networks` is missing or empty.

Example to accept a controller on another machine of the local network:

```
{
    "networks": ["192.168.1.0/24"],
    "stateUpdateIntervalSteps": 1,
    "engineUpdateIntervalSteps": 10,
    "massUpdateIntervalSteps": 10,
    "rcsUpdateIntervalSteps": 10,
    "warpStateUpdateIntervalFrames": 1,
    "pausedStateUpdateIntervalSeconds": 0.5
}
```

### Accepted sources

Packets from any other source are silently dropped before the header is read.

| Source | Rule |
|---|---|
| Loopback | `127.0.0.0/8` and `::1` |
| Tailscale | `100.64.0.0/10` |
| Config | each entry of `networks` (or `redes` when that is the key still in the file); no `/n` means `/32`; IPv4-mapped IPv6 is converted first |

### Port and second instance

- Default: UDP **47700**, on all interfaces (`0.0.0.0`).
- Game command line: `-jc2port N` changes the port (1025 to 65535; anything else falls back to 47700). `-jc2porta` still
  works. Use it for a second game instance on the same machine, each with its own port and controller.
- The socket opens once per game run and survives scene changes.

## 5. Game console

| Command | Effect |
|---|---|
| `jc_bridge` | Bridge status: port, accepted sources, controller and time of its last packet, external command active and delay, last socket error, config error |
| `jc_info` | Every field the bridge sends, under the name the code uses. Same text as a `Pedido` of `info` |
| `jc_orbit KM INC` | Request to the controller: `orbit KM INC` |
| `jc_orbit_south KM INC` | Request: `orbit_south KM INC` |
| `jc_abort` | Request: `abort` |
| `jc_diag` | Request: `diag` |
| `jc_maxq KPA` | Request: `maxq KPA` |
| `jc_maxg G` | Request: `maxg G` |
| `jc_rate DEG_S` | Request: `rate DEG_S` |

The previous commands still work and still send the previous words: `jc_orbita` (`orbita`), `jc_orbita_sul`
(`orbita_sul`), `jc_abortar` (`abortar`), `jc_taxa` (`taxa`).

Requests are sent as a Mensagem of type Pedido, numbers with a decimal point (invariant culture). The controller
interprets them; the bridge only forwards. With no controller connected the bridge says so on screen. The
controller's answer (Mensagem of type Resposta) is shown on screen.

## 6. JC2P protocol

### 6.0 Names

Packet types, fields and the Python codec use the Portuguese identifiers from `Pacotes.cs`. They are part of the
published API (a controller reads `e["AltitudeMar"]`, not an English alias). Comments, logs and on-screen notices are
English. Console requests are English (`orbit`, `orbit_south`, `abort`, `rate`). The old Portuguese words still arrive
when the old commands are used. File requests stay `craft` and `planeta`.

| Name | Meaning |
|---|---|
| Ola | hello |
| Estado | state |
| Motores | engines |
| Comando | command |
| Mensagem | message |
| Arquivo | file |
| Tanques | tanks |
| Apoastro, Periastro | apoapsis, periapsis altitude |
| AltitudeMar, AltitudeSolo | altitude above sea level, above terrain |
| Posicao, Velocidade, VelocidadeSuperficie | position, velocity, surface velocity |
| Direita, Cima, Frente | body right, up, nose |
| Inclinacao, Empuxo, DensidadeAr, Gravidade | inclination, thrust, air density, gravity |
| Estagio, AtrasoComando, Arrasto | stage, command lag, drag |
| Bicos, Translacao | nozzles, RCS translation |
| networks | extra IPv4 networks in `config.json` (the old key `redes` is still read) |

### 6.1 Encoding

- UDP, one packet per datagram, no retransmission and no acknowledgement.
- Little-endian. Types:

| Type | Bytes | Content |
|---|---|---|
| u8 | 1 | unsigned integer |
| u16 | 2 | unsigned integer |
| u32 | 4 | unsigned integer |
| i32 | 4 | signed integer, two's complement |
| f32 | 4 | IEEE 754 single precision |
| f64 | 8 | IEEE 754 double precision |
| bool | 1 | 0 false, 1 true |
| string | 1 to 5 + n | .NET `BinaryWriter.Write(string)`: length n in UTF-8 bytes with a 7-bit prefix (7 bits per byte, high bit 1 = more; 300 becomes `AC 02`), then the n bytes |
| vector | 24 | 3 × f64 (x, y, z) |

### 6.2 Header (6 bytes, every packet)

| Order | Field | Type | Value |
|---|---|---|---|
| 1 | Magic | u32 | `0x5032434A`; as bytes `4A 43 32 50` = "JC2P" |
| 2 | Version | u8 | 7 to 14 |
| 3 | Type | u8 | see 6.4 |

A packet shorter than 6 bytes, with another magic or a version outside 7 to 14 is dropped without an answer.

### 6.3 Version negotiation

- `Versao = 14` (the newest the bridge speaks), `VersaoMinima = 7`.
- `VersaoPar`: starts at 14 and becomes the version of the last valid packet received, of any type.
- The bridge reads each packet in the version of its own header and writes every packet in the current `VersaoPar`.
  A client sending v10 gets everything in v10, without the fields added later.
- There is no explicit handshake: the client picks its version with the Ola and should keep it in every packet.
- Tanques is only sent when `VersaoPar >= 10`.

History from the code: v8 time warp (Estado and Comando); v10 Tanques packet and engine `Fonte`; v11 action groups in
Comando; v12 camera in Comando; v13 physics distance in Comando; v14 UTC clock in Estado.

### 6.4 Packet types

| Type | Name | Direction | When |
|---|---|---|---|
| 1 | Ola (hello) | controller to bridge | announces the reply address |
| 2 | Estado (state) | bridge to controller | configured physics-step interval in flight; pause and warp in 7.11 |
| 3 | Motores (engines) | bridge to controller | engine set changed, and configured physics-step interval |
| 4 | Comando (command) | controller to bridge | every step while in control |
| 5 | Mensagem (message) | both | text |
| 6 | Arquivo (file) | bridge to controller | gzip file chunks |
| 7 | Tanques (tanks) | bridge to controller (v10) | together with Motores |

### 6.5 Ola (type 1)

Header only, no body. Effects on the bridge:

- the source address becomes the destination of everything the bridge sends (any valid packet does this);
- the header version becomes `VersaoPar`;
- in flight, the bridge answers with a Mensagem of type Resposta.

Outside the flight scene the bridge does not read its queue: the address is only registered once a flight scene
loads. Before the first valid packet the bridge sends nothing. Recommendation for controllers: repeat the Ola every
1 s while no Estado has arrived for 2 s.

### 6.6 Estado (type 2), bridge to controller

Reference frames:

- **Orbital**: planet-centered, non-rotating, pole on +Z, right-handed. It is the game's planet frame (pole on +Y,
  left-handed) with Y and Z swapped.
- **Body**: axes of the vehicle's center of mass transform (`CraftScript.CenterOfMass`): +X right, +Y up, +Z nose.

| Order | Field | Type | Unit and meaning | Version |
|---|---|---|---|---|
| 1 | Seq | u32 | update counter, starts at 1 in each flight scene; intentional gaps when state publication is throttled | 7 |
| 2 | TempoJogo | f64 | s, game time (`FlightState.Time`) | 7 |
| 3 | Dt | f32 | s, physics step of this state | 7 |
| 4 | Flags | u8 | FlagsEstado, see 6.7 | 7 |
| 5 | Posicao | vector | m, orbital, position from the planet center | 7 |
| 6 | Velocidade | vector | m/s, orbital, velocity relative to the non-rotating planet | 7 |
| 7 | VelocidadeSuperficie | vector | m/s, orbital, surface-relative velocity | 7 |
| 8 | Direita | vector | unit, body +X (right) in the orbital frame | 7 |
| 9 | Cima | vector | unit, body +Y (up) in the orbital frame | 7 |
| 10 | Frente | vector | unit, body +Z (nose) in the orbital frame | 7 |
| 11 | Omega | vector | rad/s, angular velocity of the active command pod's body, body axes; zero without an active pod | 7 |
| 12 | AltitudeMar | f64 | m, above sea level | 7 |
| 13 | AltitudeSolo | f64 | m, above terrain | 7 |
| 14 | Apoastro | f64 | m, apoapsis altitude | 7 |
| 15 | Periastro | f64 | m, periapsis altitude (negative on a suborbital trajectory) | 7 |
| 16 | TempoAteApoastro | f64 | s, time to apoapsis; NaN without an orbit | 7 |
| 17 | Inclinacao | f64 | rad, inclination | 7 |
| 18 | Massa | f64 | game-scaled kg (`CurrentMass`); real kg = Massa / 0.01 | 7 |
| 19 | EmpuxoAtual | f64 | game-scaled N, current thrust (`CurrentEngineThrust`), same scale as Massa | 7 |
| 20 | EmpuxoMaximo | f64 | game-scaled N, max thrust of active engines (`MaxActiveEngineThrust`) | 7 |
| 21 | DensidadeAr | f64 | kg/m³, air density at the vehicle | 7 |
| 22 | Gravidade | f64 | m/s², gravity | 7 |
| 23 | Throttle | f32 | 0 to 1, current vehicle throttle | 7 |
| 24 | EstagioAtual | i32 | current stage of the active pod; 0 without a pod | 7 |
| 25 | NumEstagios | i32 | number of stages; 0 without a pod | 7 |
| 26 | PlanetaMassa | f64 | kg, planet mass (real: use G × PlanetaMassa) | 7 |
| 27 | PlanetaRaio | f64 | m, planet radius | 7 |
| 28 | AtmosferaAltura | f64 | m, atmosphere height; 0 without a physical atmosphere | 7 |
| 29 | PlanetaRotacao | f64 | rad/s, planet rotation rate | 7 |
| 30 | AtrasoComando | i32 | update steps between the state used by the active Comando and the current bridge step; −1 without a command | 7 |
| 31 | UltimoEstagioAplicado | u32 | last `PedidoEstagio` consumed; echoed after deferred staging in FlightUpdate (see 7.6) | 7 |
| 32 | UltimoLoteAplicado | u32 | last `LoteAtivacao` accepted | 7 |
| 33 | Latitude | f64 | degrees, game convention (`GetSurfaceCoordinates`) | 7 |
| 34 | Longitude | f64 | degrees | 7 |
| 35 | RcsAtivos | i32 | 1 if an action group named "RCS" exists and is on, else 0 | 7 |
| 36 | RcsEmpuxo | f64 | real N, sum of the RCS nozzles' thrust | 7 |
| 37 | ArrastoAceleracao | f64 | m/s², drag acceleration | 7 |
| 38 | MultiplicadorTempo | f64 | current time mode multiplier (1 = real time) | 8 |
| 39 | EmWarp | bool | current time mode is warp (vehicle on rails) | 8 |
| 40 | FalhaWarp | string | game's reason for refusing the last requested warp; empty if accepted | 8 |
| 41 | RelogioUtcMs | f64 | ms since 1970-01-01 UTC, game computer clock at this step | 14 |

Reading an older version with `Pacote.LerEstado`: below v8, MultiplicadorTempo 1, EmWarp false, FalhaWarp empty;
below v14, RelogioUtcMs NaN.

Size with header: v7 371 bytes; v8 to v13 381 + n; v14 389 + n, where n is the UTF-8 length of FalhaWarp (n below
128; above that the string prefix takes more bytes). Measured on packets produced by `Pacotes.cs`.

### 6.7 FlagsEstado (u8, bits)

| Bit | Value | Name | Meaning |
|---|---|---|---|
| 0 | 1 | Pausado | game paused |
| 1 | 2 | Acelerado | time-warped step |
| 2 | 4 | NoSolo | vehicle touching the planet |
| 3 | 8 | ComandoExterno | the last applied Comando had Atitude or Throttle |

### 6.8 Motores (type 3), bridge to controller

| Order | Field | Type | Unit and meaning | Version |
|---|---|---|---|---|
| 1 | n | i32 | number of engines (0 to 4096) | 7 |
| | per engine: | | | |
| 2 | Id | i32 | part id in the craft | 7 |
| 3 | Comando | i32 | id of the owning command pod; −1 without one | 7 |
| 4 | Ativo | bool | engine active | 7 |
| 5 | Solido | bool | has a thrust curve (solid motor) | 7 |
| 6 | EmpuxoAtual | f32 | real N, current thrust | 7 |
| 7 | EmpuxoMaximo | f32 | real N, max thrust | 7 |
| 8 | RespostaThrottle | f32 | throttle units per second | 7 |
| 9 | VelocidadeGimbal | f32 | fraction per second (nozzle Lerp per step) | 7 |
| 10 | GimbalMaximo | f32 | degrees, max gimbal | 7 |
| 11 | ThrottleMinimo | f32 | 0 to 1, minimum throttle | 7 |
| 12 | LimiteThrottle | f32 | current engine limit (`_maxThrottle`) | 7 |
| 13 to 15 | Posicao | 3 × f32 | m, body axes, relative to the center of mass | 7 |
| 16 | VazaoMaxima | f32 | kg/s at throttle 1 | 7 |
| 17 | CombustivelRestante | f32 | kg left in the engine's fuel source | 7 |
| 18 | Fonte | i32 | fuel source id (matches Tanques); −1 without a source | 10 |

Sent when the set signature (ids and active state) changes, and at `engineUpdateIntervalSteps` physics steps.
The periodic schedule is independent of Estado publication.

### 6.9 Tanques (type 7, v10), bridge to controller

Sent right after each Motores, only with `VersaoPar >= 10`. Batteries and fuels without density are left out.

| Order | Field | Type | Unit and meaning |
|---|---|---|---|
| 1 | n | i32 | number of sources (0 to 4096) |
| | per source: | | |
| 2 | Id | i32 | game source id; only meaningful to match `Motor.Fonte` of the same send |
| 3 | Tipo | string | game `FuelType.Id`: "LOX/RP1", "LOX/LH2", "Monopropellant", "Solid"... |
| 4 | Massa | f64 | kg left (volume × density) |
| 5 | Capacidade | f64 | kg with full tanks |
| 6 | np | i32 | number of tank parts (0 to 20000) |
| 7 | Pecas | np × i32 | ids of the tank parts in this source |

### 6.10 Comando (type 4), controller to bridge

| Order | Field | Type | Unit and meaning | Version |
|---|---|---|---|---|
| 1 | SeqEstado | u32 | `Seq` of the Estado this command was computed from | 7 |
| 2 | Flags | u8 | FlagsComando, see 6.11 | 7 |
| 3 | Pitch | f32 | game control input (−1 to 1) | 7 |
| 4 | Yaw | f32 | same | 7 |
| 5 | Roll | f32 | same | 7 |
| 6 | Throttle | f32 | 0 to 1 (clamped by the bridge) | 7 |
| 7 | PedidoEstagio | u32 | stage request counter; see 7.6 | 7 |
| 8 | nl | i32 | number of limits (0 to 4096) | 7 |
| 9 | Limites | nl × (i32 id, f32 limit) | per-engine throttle limit, 0 to 1.2 | 7 |
| 10 | LoteAtivacao | u32 | activation batch counter; see 7.6 | 7 |
| 11 | na | i32 | number of parts to activate (0 to 20000) | 7 |
| 12 | Ativar | na × i32 | part ids (engine, decoupler, fairing...) | 7 |
| 13 | Translacao | 3 × f32 | RCS translation: right, up, forward, −1 to 1 | 7 |
| 14 | nb | i32 | number of nozzles (0 to 4096) | 7 |
| 15 | Bicos | nb × (i32 id, f32 throttle) | per-nozzle RCS, throttle 0 to 1 | 7 |
| 16 | Warp | f64 | requested time multiplier; 0 = no request | 8 |
| 17 | ng | i32 | number of groups (0 to 10) | 11 |
| 18 | GruposLigar | ng × i32 | action groups (1 to 10) to turn on | 11 |
| 19 | Camera | i32 | requested camera; 0 = no request; see 7.8 | 12 |
| 20 | DistanciaFisicaKm | i32 | km, physics distance; −1 restores the player's value; 0 = no request | 13 |

A count out of range makes the bridge drop the packet (`InvalidDataException`, warning in `Player.log`).

### 6.11 FlagsComando (u8, bits)

| Bit | Value | Name | Effect |
|---|---|---|---|
| 0 | 1 | Atitude | apply Pitch, Yaw, Roll |
| 1 | 2 | Throttle | apply Throttle |
| 2 | 4 | Destruir | FTS: cut the engine and destroy the vehicle |
| 3 | 8 | Rcs | turn on the "RCS" group and apply Translacao |
| 4 | 16 | RcsDesligar | turn off the "RCS" group (only without Rcs and RcsIndividual) |
| 5 | 32 | RcsIndividual | fire each nozzle by its throttle in Bicos |

### 6.12 Mensagem (type 5), both directions

| Order | Field | Type |
|---|---|---|
| 1 | Tipo | u8, TipoMensagem |
| 2 | Texto | string |

| Value | TipoMensagem | Controller to bridge | Bridge to controller |
|---|---|---|---|
| 0 | Aviso (notice) | text shown on the game screen | not used |
| 1 | Pedido (request) | `craft`, `planeta` (see 6.14) or `info` (the field list `jc_info` prints); other text is ignored | line from the `jc_*` console commands |
| 2 | Resposta (reply) | text shown on the game screen | reply to Ola |

### 6.13 Arquivo (type 6), bridge to controller

Each file is gzip-compressed and cut into chunks of up to **1100 bytes** of compressed data.

| Order | Field | Type | Meaning |
|---|---|---|---|
| 1 | Nome | string | logical file name, see 6.14 |
| 2 | Id | u32 | id of this send; changes with every queued file (starts at the game's `Environment.TickCount`, then +1) |
| 3 | Total | u16 | number of chunks in this send (at least 1) |
| 4 | Indice | u16 | 0 to Total − 1 |
| 5 | n | i32 | bytes in this chunk (0 to 65000) |
| 6 | Dados | n bytes | slice of the gzip stream |

Reassembly: join the Total chunks of the same Id in Indice order and decompress. There is no retransmission: a lost
chunk loses the send; request it again (craft, planeta) or wait for the next periodic send. The bridge sends at most
10 chunks per physics step.

### 6.14 Files sent

Content after gzip, all little-endian.

| Name | When | Content |
|---|---|---|
| `craft` | flight start, vehicle change, staging, `craft` request | XML of the flying craft (`CraftData.GenerateXml`), UTF-8, positions in a frame with +Y toward the nose (editor convention) |
| `motores` | with `craft`, before it | i32 n; per engine: i32 id, 6 × f32 xmin, xmax, ymin, ymax, zmin, zmax in m, mesh bounds in part axes, no plume |
| `separadores` | with `craft` | i32 n; per decoupler: i32 id (−1 disconnected), i32 joints, 3 × f32 impulse in game-scaled N·s, body axes |
| `desempenho` | with `craft` | bool has parameters; i32 n; per engine: i32 id (−1 disconnected), bool solid, bool altitude compensating, f32 ThrustOverride, f64 ṁ·Ve (N), f64 exit pressure (Pa), f64 exit area (m²), f32 max mass flow (kg/s), f32 fuel (kg), i32 nc (0 or 41), nc × f32 solid thrust curve from 0 to 1 of the burn |
| `massas` | every `massUpdateIntervalSteps` physics steps | i32 n; per part: i32 id, f32 mass (`PartData.Mass`, game scale) |
| `rcs` | every `rcsUpdateIntervalSteps` physics steps | i32 n; per nozzle: i32 id (−1 disconnected), bool multidirectional, bool active, f32 power (real N), f32 current thrust (real N), f32 throttle, 3 × f32 position (m, body axes), 3 × f32 part "up" axis (body axes; the jet leaves along −up) |
| `atmosfera` | `planeta` request | f64 step (500 m), i32 n; n × (f64 pressure Pa, f64 density kg/m³) from 0 m to the top of the atmosphere |
| `planeta` | `planeta` request, sampled in batches of 2400 cells per step | u16 width (360), u16 height (180), f32 sea level (m), u8 has water, f64 radius (m); then width × height × i16, meters above sea level; rows from +89.5° to −89.5°, columns from −179.5° to +179.5° (center of each 1° cell) |

A `planeta` request while a map is in progress is kept until that map finishes.

## 7. How the bridge applies Comando

### 7.1 Cycle

- The newest Comando replaces the previous one and is reapplied every physics step until another arrives.
- **No new Comando for more than 8 steps** (about 160 ms at 50 Hz): the bridge releases attitude, translation,
  per-nozzle RCS and engine limits, restores the player's physics distance and shows a notice on screen. Throttle
  stays where it was.
- **Throttle under controller control and 3 s of game time without Comando**: throttle 0, with a notice.
- `AtrasoComando` in Estado tells how many steps the active Comando lags behind the published Estado.

### 7.2 SeqEstado and release

- **Explicit release**: Comando with Flags 0, no Limites and a `PedidoEstagio` not above the last applied one. The
  bridge cuts the throttle, releases the controls, stores SeqEstado as released and shows a notice.
- A Comando with `SeqEstado` less than or equal to the last released one is dropped (a late packet never retakes
  control or relights the engine), unless it has the Destruir flag. The released value starts at 0 in every flight
  scene: **a Comando with SeqEstado 0 never takes control**. Controllers use this to send only camera and physics
  distance during a countdown.
- Camera and DistanciaFisicaKm apply from every Comando received, including those dropped by SeqEstado.

### 7.3 Vizzy and the game's autopilot

- On the first Comando that takes a vehicle, the bridge stops its Vizzy programs (`FlightProgramScript._process`
  set to null) and shows how many were stopped. The saved craft does not change; the programs stay stopped on that
  vehicle until the scene ends.
- With Atitude, the bridge unlocks the navball heading lock and the indicator lock (warp prograde).

### 7.4 Attitude and throttle

- Attitude: the game's `OffsetPitch`, `OffsetYaw`, `OffsetRoll` receive Pitch, Yaw, Roll; an axis without player
  input also receives the value directly. Without the flag, and with external command active on the previous step,
  the offsets go back to 0.
- Throttle: `Clamp01(Throttle)`.

### 7.5 Engine limits

Each (id, limit) pair writes the engine's private `_maxThrottle`, clamped to 0 to 1.2, keeping the original on first
use. An engine that leaves the list gets its original back. Release, Destruir and the end of the scene restore all.

### 7.6 Staging and batch activation

- `PedidoEstagio`: when it goes above the last applied value, the bridge queues one request and calls the active
  pod's `ActivateStage()` **once** in `FlightUpdate`, outside the physics step (a jump of 2 in the counter still
  stages once). The echo in `UltimoEstagioAplicado` is deferred until execution, so it can lag by one frame and is
  visible in the next state publication. If the craft changes, the pending request is discarded without releasing
  control or advancing the counter; a subsequent command can queue it again. If the stage has already changed,
  the request is acknowledged without staging again. If `ActivateStage()` throws, the request is also acknowledged
  before releasing control to prevent a duplicate stage after partial execution. The echo therefore confirms that
  the request was consumed, not necessarily that physical separation succeeded. A request queued just before a pause
  can still execute in `FlightUpdate` while paused, as with batch activation.
- `LoteAtivacao`: when it goes above the last value, the Ativar list runs on the next frame, outside the physics
  step. Parts already activated, without activation support or with stage activation type None are skipped (same
  filter as the game's `ActivateStage`). The value is echoed in `UltimoLoteAplicado`; the number of activated parts
  goes to `Player.log`.

### 7.7 RCS, warp and action groups

- RCS group: the action group (1 to 10) whose trimmed name is "RCS", case-insensitive. Craft without that group: Rcs
  only applies translation.
- Rcs: turns the group on and applies Translacao (clamped to −1 to 1) to the game's translation offsets.
- RcsIndividual: turns the group on, zeroes the game translation and replaces each simple nozzle's input with its
  throttle from Bicos (nozzles not listed get 0; multidirectional nozzles stay at 0). The game itself applies force,
  consumption and plume. Without the flag, the game computes the inputs again.
- Warp above 1: the bridge picks the game's highest time mode with a multiplier between 1 and the request; 1 or less
  returns to real time. It only switches when the mode changes. The game may refuse (engine burning, atmosphere,
  impact course): the reason goes to `FalhaWarp`. Entering a warp mode, the bridge locks the nose to prograde through
  the navball. For warp started by the bridge itself, 1 real second without Comando returns to real time
  (`FalhaWarp = "no controller command for 1 s: back to real time"`). Warp started by the player is left alone.
- GruposLigar: turns on groups 1 to 10 that are off. The bridge never turns a group off through this list.

### 7.8 Camera

A `Camera` value other than 0 and different from the last request switches the camera once; between requests the
player is free to change it.

| Value | Camera |
|---|---|
| 0 | no request |
| −1 | game orbit chase (`ModeOrbitChaseView`) |
| −2 | cinematic fly-by (`ModeFlyByCinematic`) |
| −3 | planet-aligned orbit (`ModeOrbitPlanetAligned`) |
| other negative | orbit chase |
| positive | camera part id (CameraVantage) |

Part lookup, in order: position in the XML order of the saved craft (`UserData/CraftDesigns/<name>.xml`), position
relative to the active pod (30 m tolerance, height weighted 1/5), the part itself in the scene, and finally the
registered camera of another vehicle (launch pad separated at liftoff). After 2 s without success the bridge gives up
and writes the scene's camera list to `Player.log`.

### 7.9 Physics distance and camera shake

- DistanciaFisicaKm above 0: sets the game's physics distance in km (the player's value is stored on the first
  request); −1 restores the player's value. Useful to keep pad tracking cameras in physics.
- Camera shake: **automatic, no command needed**. In flight the bridge lowers the game's Camera Shake setting with
  acceleration (thrust/mass + drag): the player's value up to 2.5 g, down to 0 at 3.5 g, zero above. It returns to the
  player's value when the flight scene ends.
- Both settings are written to the game settings (`UpdateAndCommit`). If the game is killed mid-flight, the reduced
  value stays saved.

### 7.10 FTS (Destruir)

Throttle 0, offsets zeroed, limits restored, Comando dropped; then `ExplodePart` on every part still connected to the
vehicle, once per vehicle, with a notice on screen. Destruir goes through even with an old SeqEstado.

### 7.11 Pause and warp

While paused or in warp the physics step barely runs. In those cases the bridge publishes Estado at
`warpStateUpdateIntervalFrames` rendered frames or `pausedStateUpdateIntervalSeconds` real seconds, respectively.
It reads packets and maintains the requested warp independently of the state publication interval.

## 8. Python example client

`docs/examples/jc2p.py` is a protocol codec for versions 7 to 14, standard library only. `docs/examples/client.py`
sends Ola, decodes Estado and prints a summary every 0.5 s; it only reads and sends no Comando.

```
python3 docs/examples/client.py --host 127.0.0.1 --porta 47700
```

Minimal snippet:

```
import socket, jc2p
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.sendto(jc2p.ola(), ("127.0.0.1", jc2p.PORTA))
while True:
    packet = jc2p.decodificar(s.recvfrom(65535)[0])
    if packet and packet[1] == jc2p.ESTADO:
        e = packet[2]
        print(e["Seq"], e["AltitudeMar"], e["Apoastro"])
```

With another controller running at the same time, both compete for the bridge: it answers the last address that sent
a valid packet.

Tests (`tests/test_protocol.py`):

- round trip of Estado, Motores, Tanques and Comando in several versions, with an encoder written field by field from
  `Pacotes.cs`;
- check against the real code: `tests/CsReference` compiles `Pacotes.cs` with .NET and generates packets; the Python
  codec decodes the same values and reproduces the same bytes; the other way, `Pacote.LerComando` reads the Python
  Comando with no bytes left over; versions 6 and 15 are rejected. Skipped without the `dotnet` command.

```
python3 -m unittest discover -s tests -v
```

## 9. Building

Requirements: Unity 2022.3.62f3 and the SR2 ModTools imported into a Unity project (SR2 mods are platform specific;
the macOS build needs the Mac Build Support module).

1. Copy `Assets/JunoBridge.asmdef`, `Assets/Scripts` and `Assets/Editor/Build` into the project.
2. Build from the ModTools menu or from the command line:

```
Unity -batchmode -nographics -projectPath <project> -executeMethod JunoBridge.Build.BuildCli.Build \
      -modOut <out>/JunoBridge.sr2-mod -modPlatform Windows|MacOS -logFile <log>
```

`BuildCli.Build` sets up the `ModData` (name, author, version and the `JunoBridge.dll`) and produces the
platform's `.sr2-mod` and `.sr2-mod-info`.

## 10. Layout

| Path | Content |
|---|---|
| `Assets/Scripts/Mod.cs` | mod entry point, console commands |
| `Assets/Scripts/Bridge/BridgeConfig.cs` | config.json |
| `Assets/Scripts/Bridge/Canal.cs` | UDP socket, port, accepted sources |
| `Assets/Scripts/Bridge/Bridge.cs` | per-step loop: receive, apply Comando, publish Estado |
| `Assets/Scripts/Bridge/Arquivos.cs` | file queue and the content of each file |
| `Assets/Scripts/Bridge/BridgeCameras.cs` | requested camera |
| `Assets/Scripts/Bridge/BicosRcs.cs` | per-nozzle RCS |
| `Assets/Scripts/Bridge/LeitorDeMotores.cs`, `LeitorDeTanques.cs` | Motores, Tanques, engine limits |
| `Assets/Scripts/Bridge/DistanciaDeFisica.cs`, `TremorDeCamera.cs`, `Vizzy.cs`, `Converter.cs` | game settings and reference frames |
| `Assets/Scripts/Protocol/Pacotes.cs` | protocol |
| `Assets/Editor/Build/BuildCli.cs` | command-line build |
