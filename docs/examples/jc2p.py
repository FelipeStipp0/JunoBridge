"""Codec for the JC2P protocol (Juno Bridge), versions 7 to 14, written from Assets/Scripts/Protocolo/Pacotes.cs.

Binary little-endian. Strings use the .NET BinaryWriter format: UTF-8 length with a 7-bit prefix (unsigned LEB128),
then the bytes. A bool is 1 byte (0 or 1).

No dependencies beyond the standard library. The packet bytes use the Portuguese names from Pacotes.cs.
Each of those names also has an English alias: HELLO is OLA, and a decoded state has both Apoastro and Apoapsis.
"""

import struct

MAGIA = MAGIC = 0x5032434A          # "JC2P" bytes in little-endian order: 4A 43 32 50
VERSAO = VERSION = 14
VERSAO_MINIMA = MIN_VERSION = 7
PORTA = PORT = 47700

# Packet type (header byte 5). The English name is the same number.
OLA = HELLO = 1
ESTADO = STATE = 2
MOTORES = ENGINES = 3
COMANDO = COMMAND = 4
MENSAGEM = MESSAGE = 5
ARQUIVO = FILE = 6
TANQUES = TANKS = 7

# FlagsEstado
PAUSADO = PAUSED = 1
ACELERADO = WARPED = 2
NO_SOLO = ON_GROUND = 4
COMANDO_EXTERNO = EXTERNAL_COMMAND = 8

# FlagsComando
ATITUDE = ATTITUDE = 1
THROTTLE = 2
DESTRUIR = DESTROY = 4
RCS = 8
RCS_DESLIGAR = RCS_OFF = 16
RCS_INDIVIDUAL = 32

# TipoMensagem
AVISO = NOTICE = 0
PEDIDO = REQUEST = 1
RESPOSTA = REPLY = 2

# Code name -> English key added on decode. Both keys hold the same value.
ALIASES = {
    "TempoJogo": "GameTime", "Posicao": "Position", "Velocidade": "Velocity",
    "VelocidadeSuperficie": "SurfaceVelocity", "Direita": "Right", "Cima": "Up", "Frente": "Nose",
    "AltitudeMar": "SeaLevelAltitude", "AltitudeSolo": "GroundAltitude", "Apoastro": "Apoapsis",
    "Periastro": "Periapsis", "TempoAteApoastro": "TimeToApoapsis", "Inclinacao": "Inclination",
    "Massa": "Mass", "EmpuxoAtual": "Thrust", "EmpuxoMaximo": "MaxThrust", "DensidadeAr": "AirDensity",
    "Gravidade": "Gravity", "EstagioAtual": "Stage", "NumEstagios": "StageCount",
    "PlanetaMassa": "PlanetMass", "PlanetaRaio": "PlanetRadius", "AtmosferaAltura": "AtmosphereHeight",
    "PlanetaRotacao": "PlanetRotation", "AtrasoComando": "CommandLag",
    "UltimoEstagioAplicado": "LastStage", "UltimoLoteAplicado": "LastBatch",
    "RcsAtivos": "RcsOn", "RcsEmpuxo": "RcsThrust", "ArrastoAceleracao": "Drag",
    "MultiplicadorTempo": "TimeScale", "EmWarp": "InWarp", "FalhaWarp": "WarpError",
    "RelogioUtcMs": "UtcClockMs", "Comando": "Pod", "Ativo": "Active", "Solido": "Solid",
    "RespostaThrottle": "ThrottleResponse", "VelocidadeGimbal": "GimbalRate", "GimbalMaximo": "MaxGimbal",
    "ThrottleMinimo": "MinThrottle", "LimiteThrottle": "ThrottleLimit", "VazaoMaxima": "MaxFlow",
    "CombustivelRestante": "FuelLeft", "Fonte": "Source", "Tipo": "Fuel", "Capacidade": "Capacity",
    "Pecas": "Parts", "Nome": "Name", "Indice": "Index", "Dados": "Data", "Texto": "Text",
    "Tipo": "Type",
    "SeqEstado": "StateSeq", "PedidoEstagio": "StageRequest", "Limites": "Limits",
    "LoteAtivacao": "Batch", "Ativar": "Activate", "Translacao": "Translation", "Bicos": "Nozzles",
    "GruposLigar": "GroupsOn", "DistanciaFisicaKm": "PhysicsDistanceKm",
}


class Leitor:
    def __init__(self, dados, pos=0):
        self.d = dados
        self.p = pos

    def _un(self, fmt):
        n = struct.calcsize(fmt)
        if self.p + n > len(self.d):
            raise EOFError("end of packet at position %d" % self.p)
        v = struct.unpack_from(fmt, self.d, self.p)[0]
        self.p += n
        return v

    def u8(self): return self._un("<B")
    def u16(self): return self._un("<H")
    def u32(self): return self._un("<I")
    def i32(self): return self._un("<i")
    def f32(self): return self._un("<f")
    def f64(self): return self._un("<d")
    def bool(self): return self.u8() != 0
    def vetor(self): return [self.f64(), self.f64(), self.f64()]

    def string(self):
        n, desloc = 0, 0
        while True:
            b = self.u8()
            n |= (b & 0x7F) << desloc
            if b < 0x80:
                break
            desloc += 7
        if self.p + n > len(self.d):
            raise EOFError("string past the end of the packet")
        s = self.d[self.p:self.p + n].decode("utf-8")
        self.p += n
        return s

    def bytes(self, n):
        if self.p + n > len(self.d):
            raise EOFError("data past the end of the packet")
        b = self.d[self.p:self.p + n]
        self.p += n
        return b


class Escritor:
    def __init__(self):
        self.b = bytearray()

    def u8(self, v): self.b += struct.pack("<B", v)
    def u16(self, v): self.b += struct.pack("<H", v)
    def u32(self, v): self.b += struct.pack("<I", v)
    def i32(self, v): self.b += struct.pack("<i", v)
    def f32(self, v): self.b += struct.pack("<f", v)
    def f64(self, v): self.b += struct.pack("<d", v)
    def bool(self, v): self.u8(1 if v else 0)

    def vetor(self, v):
        for x in v:
            self.f64(x)

    def string(self, s):
        dados = s.encode("utf-8")
        n = len(dados)
        while n >= 0x80:
            self.u8((n & 0x7F) | 0x80)
            n >>= 7
        self.u8(n)
        self.b += dados


def cabecalho(tipo, versao=VERSAO):
    w = Escritor()
    w.u32(MAGIA)
    w.u8(versao)
    w.u8(tipo)
    return w


def abrir(dados):
    """Validates the header. Returns (version, type, reader) or None for another protocol or version."""
    if len(dados) < 6:
        return None
    r = Leitor(dados)
    if r.u32() != MAGIA:
        return None
    versao = r.u8()
    if versao < VERSAO_MINIMA or versao > VERSAO:
        return None
    return versao, r.u8(), r


# ---------------------------------------------------------------- controller -> bridge

def ola(versao=VERSAO):
    """Hello (Ola): header only. The bridge starts replying to the source address and speaking this version."""
    return bytes(cabecalho(OLA, versao).b)


hello = ola


def mensagem(tipo, texto, versao=VERSAO):
    w = cabecalho(MENSAGEM, versao)
    w.u8(tipo)
    w.string(texto)
    return bytes(w.b)


def comando(seq_estado=0, flags=0, pitch=0.0, yaw=0.0, roll=0.0, throttle=0.0, pedido_estagio=0,
            limites=(), lote_ativacao=0, ativar=(), translacao=(0.0, 0.0, 0.0), bicos=(), warp=0.0,
            grupos_ligar=(), camera=0, distancia_fisica_km=0, versao=VERSAO,
            state_seq=None, stage_request=None, limits=None, batch=None, activate=None,
            translation=None, nozzles=None, groups_on=None, physics_distance_km=None, version=None):
    """Command (Comando) in the order of Pacote.Codificar(Comando). limits and bicos: (id, value) pairs.

    English arguments are aliases: state_seq, stage_request, limits, batch, activate, translation,
    nozzles, groups_on, physics_distance_km, version.
    """
    if state_seq is not None:
        seq_estado = state_seq
    if stage_request is not None:
        pedido_estagio = stage_request
    if limits is not None:
        limites = limits
    if batch is not None:
        lote_ativacao = batch
    if activate is not None:
        ativar = activate
    if translation is not None:
        translacao = translation
    if nozzles is not None:
        bicos = nozzles
    if groups_on is not None:
        grupos_ligar = groups_on
    if physics_distance_km is not None:
        distancia_fisica_km = physics_distance_km
    if version is not None:
        versao = version
    w = cabecalho(COMANDO, versao)
    w.u32(seq_estado)
    w.u8(flags)
    w.f32(pitch); w.f32(yaw); w.f32(roll); w.f32(throttle)
    w.u32(pedido_estagio)
    w.i32(len(limites))
    for i, v in limites:
        w.i32(i); w.f32(v)
    w.u32(lote_ativacao)
    w.i32(len(ativar))
    for i in ativar:
        w.i32(i)
    for x in translacao:
        w.f32(x)
    w.i32(len(bicos))
    for i, v in bicos:
        w.i32(i); w.f32(v)
    if versao >= 8:
        w.f64(warp)
    if versao >= 11:
        w.i32(len(grupos_ligar))
        for g in grupos_ligar:
            w.i32(g)
    if versao >= 12:
        w.i32(camera)
    if versao >= 13:
        w.i32(distancia_fisica_km)
    return bytes(w.b)


# ---------------------------------------------------------------- bridge -> controller

ESTADO_VETORES = ("Posicao", "Velocidade", "VelocidadeSuperficie", "Direita", "Cima", "Frente", "Omega")
ESTADO_F64_1 = ("AltitudeMar", "AltitudeSolo", "Apoastro", "Periastro", "TempoAteApoastro", "Inclinacao", "Massa",
                "EmpuxoAtual", "EmpuxoMaximo", "DensidadeAr", "Gravidade")


def ler_estado(r, versao):
    e = {"Seq": r.u32(), "TempoJogo": r.f64(), "Dt": r.f32(), "Flags": r.u8()}
    for nome in ESTADO_VETORES:
        e[nome] = r.vetor()
    for nome in ESTADO_F64_1:
        e[nome] = r.f64()
    e["Throttle"] = r.f32()
    e["EstagioAtual"] = r.i32()
    e["NumEstagios"] = r.i32()
    e["PlanetaMassa"] = r.f64()
    e["PlanetaRaio"] = r.f64()
    e["AtmosferaAltura"] = r.f64()
    e["PlanetaRotacao"] = r.f64()
    e["AtrasoComando"] = r.i32()
    e["UltimoEstagioAplicado"] = r.u32()
    e["UltimoLoteAplicado"] = r.u32()
    e["Latitude"] = r.f64()
    e["Longitude"] = r.f64()
    e["RcsAtivos"] = r.i32()
    e["RcsEmpuxo"] = r.f64()
    e["ArrastoAceleracao"] = r.f64()
    if versao >= 8:
        e["MultiplicadorTempo"] = r.f64()
        e["EmWarp"] = r.bool()
        e["FalhaWarp"] = r.string()
    else:
        e["MultiplicadorTempo"], e["EmWarp"], e["FalhaWarp"] = 1.0, False, ""
    e["RelogioUtcMs"] = r.f64() if versao >= 14 else float("nan")
    return e


def ler_motores(r, versao):
    n = r.i32()
    if n < 0 or n > 4096:
        raise ValueError("invalid engine count: %d" % n)
    lista = []
    for _ in range(n):
        m = {"Id": r.i32(), "Comando": r.i32(), "Ativo": r.bool(), "Solido": r.bool(),
             "EmpuxoAtual": r.f32(), "EmpuxoMaximo": r.f32(), "RespostaThrottle": r.f32(), "VelocidadeGimbal": r.f32(),
             "GimbalMaximo": r.f32(), "ThrottleMinimo": r.f32(), "LimiteThrottle": r.f32(),
             "Posicao": [r.f32(), r.f32(), r.f32()], "VazaoMaxima": r.f32(), "CombustivelRestante": r.f32()}
        m["Fonte"] = r.i32() if versao >= 10 else -1
        lista.append(m)
    return lista


def ler_tanques(r, versao):
    n = r.i32()
    if n < 0 or n > 4096:
        raise ValueError("invalid fuel source count: %d" % n)
    lista = []
    for _ in range(n):
        f = {"Id": r.i32(), "Tipo": r.string(), "Massa": r.f64(), "Capacidade": r.f64()}
        np_ = r.i32()
        if np_ < 0 or np_ > 20000:
            raise ValueError("invalid tank count: %d" % np_)
        f["Pecas"] = [r.i32() for _ in range(np_)]
        f["Fuel"] = f["Tipo"]
        lista.append(f)
    return lista


def ler_mensagem(r, versao):
    return {"Tipo": r.u8(), "Texto": r.string()}


def ler_arquivo(r, versao):
    a = {"Nome": r.string(), "Id": r.u32(), "Total": r.u16(), "Indice": r.u16()}
    n = r.i32()
    if n < 0 or n > 65000:
        raise ValueError("invalid file chunk: %d" % n)
    a["Dados"] = r.bytes(n)
    return a


def ler_comando(r, versao):
    c = {"SeqEstado": r.u32(), "Flags": r.u8(), "Pitch": r.f32(), "Yaw": r.f32(), "Roll": r.f32(),
         "Throttle": r.f32(), "PedidoEstagio": r.u32()}
    c["Limites"] = [(r.i32(), r.f32()) for _ in range(r.i32())]
    c["LoteAtivacao"] = r.u32()
    c["Ativar"] = [r.i32() for _ in range(r.i32())]
    c["Translacao"] = [r.f32(), r.f32(), r.f32()]
    c["Bicos"] = [(r.i32(), r.f32()) for _ in range(r.i32())]
    c["Warp"] = r.f64() if versao >= 8 else 0.0
    c["GruposLigar"] = [r.i32() for _ in range(r.i32())] if versao >= 11 else []
    c["Camera"] = r.i32() if versao >= 12 else 0
    c["DistanciaFisicaKm"] = r.i32() if versao >= 13 else 0
    return c


LEITORES = {ESTADO: ler_estado, MOTORES: ler_motores, TANQUES: ler_tanques, MENSAGEM: ler_mensagem,
            ARQUIVO: ler_arquivo, COMANDO: ler_comando, OLA: lambda r, v: None}


def _aliases(obj):
    """Add the English key next to each Portuguese one. Lists of records are handled too."""
    if isinstance(obj, list):
        for item in obj:
            _aliases(item)
        return obj
    if not isinstance(obj, dict):
        return obj
    extra = {ALIASES[k]: v for k, v in obj.items() if k in ALIASES and ALIASES[k] not in obj}
    obj.update(extra)
    return obj


def decodificar(dados):
    """Returns (version, type, body) or None for a packet that is ignored. Unknown type: body is None.

    Body fields keep the Portuguese name and also carry the English alias from ALIASES.
    """
    aberto = abrir(dados)
    if aberto is None:
        return None
    versao, tipo, r = aberto
    leitor = LEITORES.get(tipo)
    corpo = leitor(r, versao) if leitor else None
    return versao, tipo, _aliases(corpo)


decode = decodificar
command = comando
message = mensagem


class Remontador:
    """Joins Arquivo chunks by Id; returns (name, decompressed bytes) when the last one arrives."""

    def __init__(self):
        self.parciais = {}

    def receber(self, a):
        import gzip
        partes = self.parciais.setdefault(a["Id"], [None] * a["Total"])
        if a["Indice"] >= len(partes):
            return None
        partes[a["Indice"]] = a["Dados"]
        if any(p is None for p in partes):
            return None
        del self.parciais[a["Id"]]
        return a["Nome"], gzip.decompress(b"".join(partes))
