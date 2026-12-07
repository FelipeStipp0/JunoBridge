"""Tests for the Python JC2P codec (docs/examples/jc2p.py).

1. Round trip without the game: an encoder for Estado, Motores and Tanques written here, field by field from
   Pacotes.cs, decoded by jc2p.
2. Check against the real code: tests/ReferenciaCs compiles Assets/Scripts/Protocolo/Pacotes.cs with .NET,
   generates packets, and jc2p must decode the same values and reproduce the same bytes; the other way,
   a Comando encoded by jc2p must be read by Pacote.LerComando with no bytes left over.
   Skipped when the dotnet command is missing.

Usage: python3 -m unittest discover -s tests -v
"""

import json
import math
import os
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest

RAIZ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(RAIZ, "docs", "examples"))
import jc2p  # noqa: E402


# ------------------------------------------------------------ test encoder, in Pacote.Codificar order

def _str(s):
    d = s.encode("utf-8")
    n, out = len(d), bytearray()
    while n >= 0x80:
        out.append((n & 0x7F) | 0x80)
        n >>= 7
    out.append(n)
    return bytes(out) + d


def codificar_estado(e, versao):
    b = struct.pack("<IBB", jc2p.MAGIA, versao, jc2p.ESTADO)
    b += struct.pack("<IdfB", e["Seq"], e["TempoJogo"], e["Dt"], e["Flags"])
    for v in ("Posicao", "Velocidade", "VelocidadeSuperficie", "Direita", "Cima", "Frente", "Omega"):
        b += struct.pack("<3d", *e[v])
    b += struct.pack("<11d", e["AltitudeMar"], e["AltitudeSolo"], e["Apoastro"], e["Periastro"], e["TempoAteApoastro"],
                     e["Inclinacao"], e["Massa"], e["EmpuxoAtual"], e["EmpuxoMaximo"], e["DensidadeAr"], e["Gravidade"])
    b += struct.pack("<fii4diIIddidd", e["Throttle"], e["EstagioAtual"], e["NumEstagios"], e["PlanetaMassa"],
                     e["PlanetaRaio"], e["AtmosferaAltura"], e["PlanetaRotacao"], e["AtrasoComando"],
                     e["UltimoEstagioAplicado"], e["UltimoLoteAplicado"], e["Latitude"], e["Longitude"], e["RcsAtivos"],
                     e["RcsEmpuxo"], e["ArrastoAceleracao"])
    if versao >= 8:
        b += struct.pack("<d?", e["MultiplicadorTempo"], e["EmWarp"]) + _str(e["FalhaWarp"])
    if versao >= 14:
        b += struct.pack("<d", e["RelogioUtcMs"])
    return b


def codificar_motores(motores, versao):
    b = struct.pack("<IBBi", jc2p.MAGIA, versao, jc2p.MOTORES, len(motores))
    for m in motores:
        b += struct.pack("<ii??7f3f2f", m["Id"], m["Comando"], m["Ativo"], m["Solido"], m["EmpuxoAtual"],
                         m["EmpuxoMaximo"], m["RespostaThrottle"], m["VelocidadeGimbal"], m["GimbalMaximo"],
                         m["ThrottleMinimo"], m["LimiteThrottle"], *m["Posicao"], m["VazaoMaxima"],
                         m["CombustivelRestante"])
        if versao >= 10:
            b += struct.pack("<i", m["Fonte"])
    return b


def codificar_tanques(fontes, versao=14):
    b = struct.pack("<IBBi", jc2p.MAGIA, versao, jc2p.TANQUES, len(fontes))
    for f in fontes:
        b += struct.pack("<i", f["Id"]) + _str(f["Tipo"]) + struct.pack("<ddi", f["Massa"], f["Capacidade"], len(f["Pecas"]))
        b += b"".join(struct.pack("<i", p) for p in f["Pecas"])
    return b


ESTADO = {
    "Seq": 42, "TempoJogo": 1234.5, "Dt": 0.02, "Flags": jc2p.COMANDO_EXTERNO | jc2p.NO_SOLO,
    "Posicao": [1.0, 2.0, 3.0], "Velocidade": [4.0, 5.0, 6.0], "VelocidadeSuperficie": [7.0, 8.0, 9.0],
    "Direita": [1.0, 0.0, 0.0], "Cima": [0.0, 1.0, 0.0], "Frente": [0.0, 0.0, 1.0], "Omega": [0.1, 0.2, 0.3],
    "AltitudeMar": 100.0, "AltitudeSolo": 90.0, "Apoastro": 2e5, "Periastro": -6e6, "TempoAteApoastro": 60.0,
    "Inclinacao": 0.5, "Massa": 5e5, "EmpuxoAtual": 7e6, "EmpuxoMaximo": 8e6, "DensidadeAr": 1.2, "Gravidade": 9.8,
    "Throttle": 0.5, "EstagioAtual": 0, "NumEstagios": 3, "PlanetaMassa": 5.97e24, "PlanetaRaio": 6.371e6,
    "AtmosferaAltura": 1.4e5, "PlanetaRotacao": 7.29e-5, "AtrasoComando": -1, "UltimoEstagioAplicado": 0,
    "UltimoLoteAplicado": 0, "Latitude": -23.5, "Longitude": -46.6, "RcsAtivos": 0, "RcsEmpuxo": 0.0,
    "ArrastoAceleracao": 0.3, "MultiplicadorTempo": 1.0, "EmWarp": False, "FalhaWarp": "ação recusada", "RelogioUtcMs": 1.7e12,
}


def f32(x):
    return struct.unpack("<f", struct.pack("<f", x))[0]


class IdaEVolta(unittest.TestCase):
    def test_estado_todas_as_versoes(self):
        for versao in (7, 8, 13, 14):
            v, tipo, e = jc2p.decodificar(codificar_estado(ESTADO, versao))
            self.assertEqual((v, tipo), (versao, jc2p.ESTADO))
            self.assertAlmostEqual(e["Dt"], f32(0.02), places=9)
            self.assertEqual(e["Posicao"], ESTADO["Posicao"])
            self.assertEqual(e["Longitude"], ESTADO["Longitude"])
            if versao >= 8:
                self.assertEqual(e["FalhaWarp"], "ação recusada")
            else:
                self.assertEqual((e["MultiplicadorTempo"], e["EmWarp"], e["FalhaWarp"]), (1.0, False, ""))
            if versao >= 14:
                self.assertEqual(e["RelogioUtcMs"], 1.7e12)
            else:
                self.assertTrue(math.isnan(e["RelogioUtcMs"]))

    def test_motores_e_tanques(self):
        m = {"Id": 5, "Comando": -1, "Ativo": True, "Solido": False, "EmpuxoAtual": 1.0, "EmpuxoMaximo": 2.0,
             "RespostaThrottle": 3.0, "VelocidadeGimbal": 4.0, "GimbalMaximo": 5.0, "ThrottleMinimo": 0.25,
             "LimiteThrottle": 1.0, "Posicao": [0.5, 1.5, -2.5], "VazaoMaxima": 6.0, "CombustivelRestante": 7.0,
             "Fonte": 9}
        for versao in (9, 10, 14):
            _, _, lista = jc2p.decodificar(codificar_motores([m, m], versao))
            self.assertEqual(len(lista), 2)
            self.assertEqual(lista[1]["Fonte"], 9 if versao >= 10 else -1)
            self.assertEqual(lista[0]["Posicao"], [0.5, 1.5, -2.5])
        fontes = [{"Id": 1, "Tipo": "LOX/LH2", "Massa": 10.5, "Capacidade": 20.0, "Pecas": [3, 4]}]
        _, _, lido = jc2p.decodificar(codificar_tanques(fontes))
        self.assertEqual({k: lido[0][k] for k in fontes[0]}, fontes[0])
        self.assertEqual(lido[0]["Fuel"], "LOX/LH2")

    def test_comando_ida_e_volta(self):
        for versao in (7, 8, 11, 12, 13, 14):
            p = jc2p.comando(9, jc2p.ATITUDE | jc2p.THROTTLE, pitch=0.5, throttle=1.0, limites=[(1, 0.5)],
                             ativar=[2, 3], bicos=[(4, 0.25)], warp=10.0, grupos_ligar=[1], camera=-1,
                             distancia_fisica_km=-1, versao=versao)
            v, tipo, c = jc2p.decodificar(p)
            self.assertEqual((v, tipo), (versao, jc2p.COMANDO))
            self.assertEqual(c["Ativar"], [2, 3])
            self.assertEqual(c["Warp"], 10.0 if versao >= 8 else 0.0)
            self.assertEqual(c["GruposLigar"], [1] if versao >= 11 else [])
            self.assertEqual(c["Camera"], -1 if versao >= 12 else 0)
            self.assertEqual(c["DistanciaFisicaKm"], -1 if versao >= 13 else 0)
            self.assertEqual(c["StateSeq"], 9)
            ingles = jc2p.command(state_seq=9, flags=jc2p.ATTITUDE | jc2p.THROTTLE, pitch=0.5, throttle=1.0,
                                  limits=[(1, 0.5)], activate=[2, 3], nozzles=[(4, 0.25)], warp=10.0,
                                  groups_on=[1], camera=-1, physics_distance_km=-1, version=versao)
            self.assertEqual(ingles, p)

    def test_cabecalho_rejeita(self):
        self.assertIsNone(jc2p.decodificar(b"JC2P"))
        self.assertIsNone(jc2p.decodificar(struct.pack("<IBB", 0x12345678, 14, 2)))
        self.assertIsNone(jc2p.decodificar(struct.pack("<IBB", jc2p.MAGIA, 6, 2)))
        self.assertIsNone(jc2p.decodificar(struct.pack("<IBB", jc2p.MAGIA, 15, 2)))
        self.assertEqual(jc2p.ola()[:4], b"JC2P")

    def test_string_longa_prefixo_de_dois_bytes(self):
        texto = "x" * 300
        _, _, m = jc2p.decodificar(jc2p.mensagem(jc2p.AVISO, texto))
        self.assertEqual(m["Texto"], texto)
        self.assertEqual(jc2p.mensagem(jc2p.AVISO, texto)[7:9], bytes([0xAC, 0x02]))


DOTNET = shutil.which("dotnet")


@unittest.skipIf(DOTNET is None, "dotnet missing: check against Pacotes.cs skipped")
class ContraPacotesCs(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.mkdtemp(prefix="jc2p-")
        projeto = os.path.join(RAIZ, "tests", "ReferenciaCs")
        cls.saida = os.path.join(cls.tmp, "bin")
        subprocess.run([DOTNET, "build", projeto, "-c", "Release", "-o", cls.saida, "--nologo", "-v", "q"],
                       check=True, capture_output=True)
        cls.exe = [DOTNET, os.path.join(cls.saida, "ReferenciaCs.dll")]
        cls.pasta = os.path.join(cls.tmp, "pacotes")
        subprocess.run(cls.exe + ["gerar", cls.pasta], check=True)

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.tmp, ignore_errors=True)

    def ler(self, nome):
        with open(os.path.join(self.pasta, nome + ".bin"), "rb") as f:
            dados = f.read()
        with open(os.path.join(self.pasta, nome + ".json"), encoding="utf-8") as f:
            valores = json.load(f, parse_constant=float)
        return dados, valores

    def comparar(self, lido, esperado, caminho=""):
        if isinstance(esperado, dict):
            for k, v in esperado.items():
                self.comparar(lido[k], v, caminho + "." + k)
        elif isinstance(esperado, list):
            self.assertEqual(len(lido), len(esperado), caminho)
            for i, (a, b) in enumerate(zip(lido, esperado)):
                self.comparar(a, b, "%s[%d]" % (caminho, i))
        elif isinstance(esperado, float) and math.isnan(esperado):
            self.assertTrue(math.isnan(lido), caminho)
        elif isinstance(esperado, (int, float)) and not isinstance(esperado, bool):
            self.assertTrue(math.isclose(lido, esperado, rel_tol=1e-6, abs_tol=1e-12), "%s: %r != %r" % (caminho, lido, esperado))
        else:
            self.assertEqual(lido, esperado, caminho)

    def test_estado(self):
        for versao in (14, 13, 8, 7):
            dados, valores = self.ler("estado_v%d" % versao)
            v, tipo, e = jc2p.decodificar(dados)
            self.assertEqual((v, tipo), (versao, jc2p.ESTADO))
            if versao < 8:
                valores.update(MultiplicadorTempo=1.0, EmWarp=False, FalhaWarp="")
            if versao < 14:
                valores["RelogioUtcMs"] = float("nan")
            self.comparar(e, valores)
            self.assertEqual(e["Apoapsis"], e["Apoastro"])
            self.assertEqual(jc2p.hello(), jc2p.ola())
            self.assertEqual(jc2p.HELLO, jc2p.OLA)
            # The test encoder reproduces the C# bytes.
            self.assertEqual(codificar_estado(valores, versao), dados)

    def test_motores(self):
        for versao in (14, 9):
            dados, valores = self.ler("motores_v%d" % versao)
            v, _, lista = jc2p.decodificar(dados)
            if versao < 10:
                for m in valores:
                    m["Fonte"] = -1
            self.comparar(lista, valores)
            self.assertEqual(codificar_motores(valores, versao), dados)

    def test_tanques_mensagem_ola(self):
        dados, valores = self.ler("tanques")
        self.assertEqual(codificar_tanques(valores), dados)
        self.comparar(jc2p.decodificar(dados)[2], valores)
        dados, valores = self.ler("mensagem")
        self.comparar(jc2p.decodificar(dados)[2], valores)
        self.assertEqual(jc2p.mensagem(valores["Tipo"], valores["Texto"]), dados)
        dados, _ = self.ler("ola")
        self.assertEqual(jc2p.ola(), dados)

    def test_comando_do_cs(self):
        for versao in (14, 7):
            dados, valores = self.ler("comando_v%d" % versao)
            _, _, c = jc2p.decodificar(dados)
            if versao < 8:
                valores["Warp"] = 0.0
            if versao < 11:
                valores["GruposLigar"] = []
            if versao < 12:
                valores["Camera"] = 0
            if versao < 13:
                valores["DistanciaFisicaKm"] = 0
            valores["Limites"] = [[kv["Key"], kv["Value"]] for kv in valores["Limites"]]
            valores["Bicos"] = [[kv["Key"], kv["Value"]] for kv in valores["Bicos"]]
            c["Limites"] = [list(x) for x in c["Limites"]]
            c["Bicos"] = [list(x) for x in c["Bicos"]]
            del valores["Ativar"]  # compared below, as integers
            self.comparar(c, valores)
            self.assertEqual(c["Ativar"], [10, 11])

    def test_comando_do_python_lido_pelo_cs(self):
        for versao in (14, 12, 7):
            p = jc2p.comando(77, jc2p.ATITUDE | jc2p.RCS, pitch=0.5, yaw=-0.25, roll=0.125, throttle=0.75,
                             pedido_estagio=1, limites=[(12, 0.5)], lote_ativacao=3, ativar=[1, 2, 3],
                             translacao=(0.5, 0.0, -0.5), bicos=[(100, 1.0)], warp=100.0, grupos_ligar=[4, 5],
                             camera=1949, distancia_fisica_km=40, versao=versao)
            caminho = os.path.join(self.tmp, "comando_py_%d.bin" % versao)
            with open(caminho, "wb") as f:
                f.write(p)
            r = json.loads(subprocess.run(self.exe + ["ler", caminho], check=True, capture_output=True, text=True).stdout)
            self.assertEqual((r["versao"], r["tipo"]), (versao, jc2p.COMANDO))
            self.assertTrue(r["consumiuTudo"], "bytes left over in the packet")
            c = r["valor"]
            self.assertEqual(c["SeqEstado"], 77)
            self.assertEqual(c["Ativar"], [1, 2, 3])
            self.assertEqual(c["Bicos"], [{"Key": 100, "Value": 1.0}])
            self.assertEqual(c["Warp"], 100.0 if versao >= 8 else 0.0)
            self.assertEqual(c["GruposLigar"], [4, 5] if versao >= 11 else [])
            self.assertEqual(c["Camera"], 1949 if versao >= 12 else 0)
            self.assertEqual(c["DistanciaFisicaKm"], 40 if versao >= 13 else 0)

    def test_versao_fora_da_faixa_rejeitada_pelo_cs(self):
        for versao in (6, 15):
            caminho = os.path.join(self.tmp, "ola_%d.bin" % versao)
            with open(caminho, "wb") as f:
                f.write(jc2p.ola(versao))
            r = json.loads(subprocess.run(self.exe + ["ler", caminho], check=True, capture_output=True, text=True).stdout)
            self.assertTrue(r.get("rejeitado"))

    def test_arquivo_em_pedacos(self):
        nomes = sorted((n for n in os.listdir(self.pasta) if n.startswith("arquivo_") and n.endswith(".bin")),
                       key=lambda n: int(n[8:-4]))
        self.assertGreater(len(nomes), 1)
        rem, final = jc2p.Remontador(), None
        for n in reversed(nomes):  # out of order, the way UDP can deliver them
            with open(os.path.join(self.pasta, n), "rb") as f:
                _, tipo, a = jc2p.decodificar(f.read())
            self.assertEqual(tipo, jc2p.ARQUIVO)
            self.assertLessEqual(len(a["Dados"]), 1100)
            self.assertEqual((a["Nome"], a["Id"], a["Total"]), ("craft", 0xABCDEF01, len(nomes)))
            final = rem.receber(a) or final
        with open(os.path.join(self.pasta, "arquivo_bruto.dat"), "rb") as f:
            self.assertEqual(final, ("craft", f.read()))


if __name__ == "__main__":
    unittest.main()
