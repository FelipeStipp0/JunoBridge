"""Minimal bridge client: sends Ola, receives and decodes Estado. Read only: it sends no Comando.

Usage: python3 client.py [--host 127.0.0.1] [--porta 47700] [--segundos 0]

The bridge replies only to the last address that sent a valid packet. With another controller running
at the same time, the two compete for the bridge (each Ola or Comando pulls the stream to whoever sent it).
"""

import argparse
import math
import os
import socket
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import jc2p  # noqa: E402


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--porta", type=int, default=jc2p.PORTA)
    ap.add_argument("--segundos", type=float, default=0, help="0 = until Ctrl+C")
    a = ap.parse_args()

    bridge = (a.host, a.porta)
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.settimeout(0.2)
    remontador = jc2p.Remontador()
    inicio = ultimo_ola = ultimo_estado = ultima_linha = 0.0
    inicio = time.monotonic()
    while a.segundos <= 0 or time.monotonic() - inicio < a.segundos:
        agora = time.monotonic()
        # No Estado for 2 s: announce the address again (the game may have restarted or left the flight).
        if agora - ultimo_estado > 2 and agora - ultimo_ola >= 1:
            s.sendto(jc2p.ola(), bridge)
            ultimo_ola = agora
        try:
            dados, _ = s.recvfrom(65535)
        except socket.timeout:
            continue
        pacote = jc2p.decodificar(dados)
        if pacote is None:
            continue
        versao, tipo, c = pacote
        if tipo == jc2p.ESTADO:
            ultimo_estado = agora
            if agora - ultima_linha >= 0.5:
                ultima_linha = agora
                v = math.sqrt(sum(x * x for x in c["Velocidade"]))
                print("v%d seq %d t %.2f s alt %.0f m v %.1f m/s ap %.0f m pe %.0f m mass %.0f kg thr %.2f stage %d/%d flags %d"
                      % (versao, c["Seq"], c["TempoJogo"], c["AltitudeMar"], v, c["Apoastro"], c["Periastro"],
                         c["Massa"], c["Throttle"], c["EstagioAtual"], c["NumEstagios"], c["Flags"]))
        elif tipo == jc2p.MENSAGEM:
            print("message type %d: %s" % (c["Tipo"], c["Texto"]))
        elif tipo == jc2p.ARQUIVO:
            pronto = remontador.receber(c)
            if pronto and pronto[0] == "craft":
                print("craft file: %d bytes of XML" % len(pronto[1]))


if __name__ == "__main__":
    main()
