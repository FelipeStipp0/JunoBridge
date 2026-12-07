namespace JunoControl2.Ponte
{
    using System;
    using System.Net;
    using System.Net.Sockets;
    using JunoControl2.Protocolo;
    using UnityEngine;

    /// <summary>
    /// The bridge's UDP socket, one per game session (it survives scene changes).
    /// Listens on port 47700 (or the port from -jc2port N on the game command line, for a second instance on the
    /// same computer) and accepts only a local source, Tailscale or the networks in the mod's config.json. It replies
    /// to the address of the last valid packet received.
    /// </summary>
    public static class Canal
    {
        private static UdpClient _udp;

        /// <summary>Bridge port: -jc2port N on the command line (-jc2porta still works), otherwise 47700.</summary>
        public static readonly int Porta = LerPorta();

        private static int LerPorta()
        {
            try
            {
                var a = Environment.GetCommandLineArgs();
                for (int i = 0; i + 1 < a.Length; i++)
                    if ((a[i] == "-jc2port" || a[i] == "-jc2porta") && int.TryParse(a[i + 1], out int p) && p > 1024 && p < 65536) return p;
            }
            catch (Exception) { }
            return Pacote.PortaMod;
        }

        public static IPEndPoint Cliente { get; private set; }

        /// <summary>Real time (s) of the controller's last valid packet.</summary>
        public static float UltimoContato { get; private set; } = -1;

        public static string Erro { get; private set; } = "";

        public static bool Aberto => _udp != null;

        public static void Abrir()
        {
            if (_udp != null) return;
            try
            {
                // All interfaces, but only a local or Tailscale source is accepted (see OrigemPermitida).
                _udp = new UdpClient(new IPEndPoint(IPAddress.Any, Porta));
                _udp.Client.Blocking = false;
                // Windows: without this, an ICMP "port unreachable" from an earlier send makes Receive throw 10054.
                const int SioUdpConnReset = -1744830452;
                try { _udp.Client.IOControl(SioUdpConnReset, new byte[] { 0 }, null); } catch (Exception) { }
                Erro = "";
            }
            catch (SocketException ex)
            {
                _udp = null;
                Erro = "UDP port " + Porta + ": " + ex.SocketErrorCode + " (" + ex.ErrorCode + ")";
                Debug.LogError("Juno Bridge: " + Erro);
            }
        }

        /// <summary>Next valid packet, or false when the queue is empty.</summary>
        public static bool Receber(out Tipo tipo, out System.IO.BinaryReader leitor)
        {
            tipo = 0;
            leitor = null;
            if (_udp == null) return false;
            while (true)
            {
                if (_udp.Available <= 0) return false;
                IPEndPoint de = null;
                byte[] dados;
                try
                {
                    dados = _udp.Receive(ref de);
                }
                catch (SocketException ex)
                {
                    if (ex.SocketErrorCode == SocketError.WouldBlock) return false;
                    Erro = "receive: " + ex.SocketErrorCode;
                    continue;
                }
                if (!OrigemPermitida(de.Address)) continue;
                if (!Pacote.Abrir(dados, dados.Length, out tipo, out leitor)) continue;
                Cliente = de;
                UltimoContato = Time.realtimeSinceStartup;
                return true;
            }
        }

        /// <summary>
        /// 127.0.0.0/8, 100.64.0.0/10 (the Tailscale range) or one of the networks in the mod's config.json (default:
        /// none; see ConfigDaPonte). Any other source is ignored.
        /// </summary>
        public static bool OrigemPermitida(IPAddress endereco)
        {
            if (IPAddress.IsLoopback(endereco)) return true;
            if (endereco.IsIPv4MappedToIPv6) endereco = endereco.MapToIPv4();
            if (endereco.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = endereco.GetAddressBytes();
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return true;
            var redes = ConfigDaPonte.Atual?.networks;
            if (redes != null) foreach (var r in redes) if (NaRede(b, r)) return true;
            return false;
        }

        /// <summary>IPv4 address inside "a.b.c.d/n".</summary>
        public static bool NaRede(byte[] ip, string rede)
        {
            if (string.IsNullOrEmpty(rede)) return false;
            string[] p = rede.Split('/');
            if (!IPAddress.TryParse(p[0], out var baseIp) || baseIp.AddressFamily != AddressFamily.InterNetwork) return false;
            int bits = p.Length > 1 && int.TryParse(p[1], out int n) ? n : 32;
            byte[] r = baseIp.GetAddressBytes();
            for (int i = 0; i < 4; i++)
            {
                int resto = bits - i * 8;
                if (resto <= 0) break;
                int mascara = resto >= 8 ? 0xFF : (0xFF << (8 - resto)) & 0xFF;
                if ((ip[i] & mascara) != (r[i] & mascara)) return false;
            }
            return true;
        }

        public static void Enviar(byte[] pacote)
        {
            if (_udp == null || Cliente == null || pacote == null) return;
            try
            {
                _udp.Send(pacote, pacote.Length, Cliente);
            }
            catch (SocketException ex)
            {
                if (ex.SocketErrorCode != SocketError.WouldBlock) Erro = "send: " + ex.SocketErrorCode;
            }
        }

        public static void Avisar(TipoMensagem tipo, string texto) => Enviar(Pacote.Codificar(new Mensagem { Tipo = tipo, Texto = texto }));
    }
}
