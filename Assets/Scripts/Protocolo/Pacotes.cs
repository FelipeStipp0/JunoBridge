namespace JunoControl2.Protocolo
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    /// <summary>
    /// UDP packets between the mod (the bridge) and the external controller. Binary, little-endian.
    /// Header: magic (u32 "JC2P"), version (u8), type (u8).
    /// Position and direction vectors are in the planet's orbital frame (pole on +Z, right-handed).
    /// Body vectors: the craft's CenterOfMass frame (+Z nose, +X right, +Y up).
    /// </summary>
    public enum Tipo : byte
    {
        Ola = 1,        // controller → mod: announces the reply address
        Estado = 2,     // mod → controller, every physics step
        Motores = 3,    // mod → controller, whenever the engine set changes and every 0.5 s
        Comando = 4,    // controller → mod
        Mensagem = 5,   // both directions
        Arquivo = 6,    // mod → controller: craft XML or planet map, gzip in chunks
        Tanques = 7,    // mod → controller (v10): the craft's fuel sources, sent with Motores
    }

    [Flags]
    public enum FlagsEstado : byte
    {
        Nenhuma = 0,
        Pausado = 1,
        Acelerado = 2,
        NoSolo = 4,
        ComandoExterno = 8,   // the mod is applying the controller's commands on this step
    }

    [Flags]
    public enum FlagsComando : byte
    {
        Nenhuma = 0,
        Atitude = 1,
        Throttle = 2,
        Destruir = 4,   // FTS: the bridge cuts the engine and destroys the vehicle
        Rcs = 8,        // turns on the "RCS" activation group and applies translation (Translacao)
        RcsDesligar = 16, // turns off the "RCS" activation group (main-engine burn: attitude from the gimbal)
        RcsIndividual = 32, // each nozzle by its throttle in Bicos; the game fires none from its own inputs
    }

    public enum TipoMensagem : byte
    {
        Aviso = 0,     // controller → mod: show on the game screen
        Pedido = 1,    // mod → controller: a line from the game console; controller → mod: "craft" or "planeta"
        Resposta = 2,  // controller → mod: reply to a request
    }

    public class Estado
    {
        public uint Seq;
        public double TempoJogo;
        public float Dt;
        public FlagsEstado Flags;
        public double[] Posicao = new double[3];
        public double[] Velocidade = new double[3];
        public double[] VelocidadeSuperficie = new double[3];
        public double[] Direita = new double[3];
        public double[] Cima = new double[3];
        public double[] Frente = new double[3];
        public double[] Omega = new double[3];
        public double AltitudeMar;
        public double AltitudeSolo;
        public double Apoastro;
        public double Periastro;
        public double TempoAteApoastro;
        public double Inclinacao;
        public double Massa;
        public double EmpuxoAtual;
        public double EmpuxoMaximo;
        public double DensidadeAr;
        public double Gravidade;
        public float Throttle;
        public int EstagioAtual;
        public int NumEstagios;
        public double PlanetaMassa;
        public double PlanetaRaio;
        public double AtmosferaAltura;
        public double PlanetaRotacao;
        public int AtrasoComando;        // steps between the Estado the last Comando used and the current one; −1 with no command
        public uint UltimoEstagioAplicado;
        public uint UltimoLoteAplicado;  // last part-activation batch the bridge ran
        public double Latitude;          // degrees, game convention (GetSurfaceCoordinates)
        public double Longitude;         // degrees
        public int RcsAtivos;            // 1 if an action group named "RCS" exists and is on, else 0
        public double RcsEmpuxo;         // summed current thrust of the RCS nozzles, real N
        public double ArrastoAceleracao; // craft drag acceleration (ICraftFlightData.DragAccelerationMagnitude), m/s²
        public double MultiplicadorTempo; // game's current time multiplier (1 = real time, 0 = paused)
        public bool EmWarp;              // warp mode (physics off, vehicle on rails)
        public string FalhaWarp = "";    // game's reason for refusing the last requested warp (empty if it accepted)
        public double RelogioUtcMs;      // v14: game computer clock at this step (ms since 1970, UTC); syncs two instances
    }

    /// <summary>One chunk of a gzip file. Id changes on every send; the receiver joins Total chunks.</summary>
    public class Arquivo
    {
        public const int TamanhoPedaco = 1100;
        public string Nome = "";
        public uint Id;
        public ushort Total;
        public ushort Indice;
        public byte[] Dados = new byte[0];
    }

    public class Motor
    {
        public int Id;                   // part id in the craft
        public int Comando;              // id of the owning command pod's part, −1 with no owner
        public bool Ativo;
        public bool Solido;
        public float EmpuxoAtual;
        public float EmpuxoMaximo;
        public float RespostaThrottle;   // throttle units per second (the game's StepTowards)
        public float VelocidadeGimbal;   // fraction per second (nozzle Lerp on each physics step)
        public float GimbalMaximo;       // degrees
        public float ThrottleMinimo;
        public float LimiteThrottle;     // the engine's _maxThrottle
        public float VazaoMaxima;        // kg/s at throttle 1 (MaximumMassFlowRate)
        public float CombustivelRestante; // kg left in the engine's fuel source (RemainingFuel)
        public int Fonte = -1;           // v10: fuel source id (FonteCombustivel.Id), −1 with no source
        public float[] Posicao = new float[3]; // body axes, relative to the center of mass
    }

    /// <summary>
    /// A craft fuel source (the game's CraftFuelSource): the connected tanks that feed the same engines together.
    /// Mass and capacity in kg by the same formula as the engine's RemainingFuel (volume × fuel density).
    /// </summary>
    public class FonteCombustivel
    {
        public int Id;                   // game source id; only meaningful matched against Motor.Fonte from the same step
        public string Tipo = "";         // game FuelType.Id: "LOX/RP1", "LOX/LH2", "Monopropellant", "Solid"...
        public double Massa;             // kg left
        public double Capacidade;        // kg with the tanks full
        public List<int> Pecas = new List<int>();   // ids of the tank parts in this source
    }

    public class Comando
    {
        public uint SeqEstado;
        public FlagsComando Flags;
        public float Pitch;
        public float Yaw;
        public float Roll;
        public float Throttle;
        public uint PedidoEstagio;       // counter: the mod stages once when this passes the last applied value
        public uint LoteAtivacao;        // counter: the mod activates the parts in Ativar when this passes the last applied value
        public List<int> Ativar = new List<int>();   // part ids to activate (engine, decoupler, fairing...)
        public List<KeyValuePair<int, float>> Limites = new List<KeyValuePair<int, float>>();
        public float[] Translacao = new float[3];    // RCS: the game's TranslateRight, TranslateUp, TranslateForward (−1 to 1)
        public List<KeyValuePair<int, float>> Bicos = new List<KeyValuePair<int, float>>();   // per-nozzle RCS: nozzle id, throttle 0 to 1
        public double Warp;              // requested time multiplier (the game's highest mode up to it); 0 = no request
        public List<int> GruposLigar = new List<int>();   // v11: action groups (1 to 10) to turn on; the mod turns on the ones that are off
        public int Camera;               // v12: requested camera: camera part id, −1 = game orbit chase, 0 = no request
        public int DistanciaFisicaKm;    // v13: requested physics distance (km); −1 restores the player's value, 0 = no request
    }

    public class Mensagem
    {
        public TipoMensagem Tipo;
        public string Texto = "";
    }

    public static class Pacote
    {
        public const uint Magia = 0x5032434A; // "JC2P"
        public const byte Versao = 14;           // v14: game computer UTC clock in Estado; v13: physics distance in Comando; v12: requested camera in Comando; v11: action groups to turn on in Comando; v10: Tanques packet and each engine's fuel source
        public const byte VersaoMinima = 7;      // v7: no warp fields; a controller can still talk to an older mod
        /// <summary>Version of the last packet received from the other side; outgoing packets use it (never above Versao).</summary>
        public static byte VersaoPar = Versao;
        public const int PortaMod = 47700;

        private static BinaryWriter Iniciar(MemoryStream m, Tipo tipo)
        {
            var w = new BinaryWriter(m, Encoding.UTF8);
            w.Write(Magia);
            w.Write(VersaoPar);
            w.Write((byte)tipo);
            return w;
        }

        private static void Vetor(BinaryWriter w, double[] v) { w.Write(v[0]); w.Write(v[1]); w.Write(v[2]); }

        private static void Vetor(BinaryReader r, double[] v) { v[0] = r.ReadDouble(); v[1] = r.ReadDouble(); v[2] = r.ReadDouble(); }

        public static byte[] Ola()
        {
            using (var m = new MemoryStream())
            {
                Iniciar(m, Tipo.Ola).Flush();
                return m.ToArray();
            }
        }

        public static byte[] Codificar(Estado e)
        {
            using (var m = new MemoryStream(512))
            {
                var w = Iniciar(m, Tipo.Estado);
                w.Write(e.Seq); w.Write(e.TempoJogo); w.Write(e.Dt); w.Write((byte)e.Flags);
                Vetor(w, e.Posicao); Vetor(w, e.Velocidade); Vetor(w, e.VelocidadeSuperficie);
                Vetor(w, e.Direita); Vetor(w, e.Cima); Vetor(w, e.Frente); Vetor(w, e.Omega);
                w.Write(e.AltitudeMar); w.Write(e.AltitudeSolo); w.Write(e.Apoastro); w.Write(e.Periastro);
                w.Write(e.TempoAteApoastro); w.Write(e.Inclinacao); w.Write(e.Massa); w.Write(e.EmpuxoAtual);
                w.Write(e.EmpuxoMaximo); w.Write(e.DensidadeAr); w.Write(e.Gravidade); w.Write(e.Throttle);
                w.Write(e.EstagioAtual); w.Write(e.NumEstagios); w.Write(e.PlanetaMassa); w.Write(e.PlanetaRaio);
                w.Write(e.AtmosferaAltura); w.Write(e.PlanetaRotacao); w.Write(e.AtrasoComando); w.Write(e.UltimoEstagioAplicado);
                w.Write(e.UltimoLoteAplicado); w.Write(e.Latitude); w.Write(e.Longitude);
                w.Write(e.RcsAtivos); w.Write(e.RcsEmpuxo); w.Write(e.ArrastoAceleracao);
                if (VersaoPar >= 8) { w.Write(e.MultiplicadorTempo); w.Write(e.EmWarp); w.Write(e.FalhaWarp ?? ""); }
                if (VersaoPar >= 14) w.Write(e.RelogioUtcMs);
                w.Flush();
                return m.ToArray();
            }
        }

        public static byte[] Codificar(IList<Motor> motores)
        {
            using (var m = new MemoryStream(64 + 64 * motores.Count))
            {
                var w = Iniciar(m, Tipo.Motores);
                w.Write(motores.Count);
                foreach (var x in motores)
                {
                    w.Write(x.Id); w.Write(x.Comando); w.Write(x.Ativo); w.Write(x.Solido);
                    w.Write(x.EmpuxoAtual); w.Write(x.EmpuxoMaximo); w.Write(x.RespostaThrottle); w.Write(x.VelocidadeGimbal);
                    w.Write(x.GimbalMaximo); w.Write(x.ThrottleMinimo); w.Write(x.LimiteThrottle);
                    w.Write(x.Posicao[0]); w.Write(x.Posicao[1]); w.Write(x.Posicao[2]);
                    w.Write(x.VazaoMaxima); w.Write(x.CombustivelRestante);
                    if (VersaoPar >= 10) w.Write(x.Fonte);
                }
                w.Flush();
                return m.ToArray();
            }
        }

        public static byte[] Codificar(Comando c)
        {
            using (var m = new MemoryStream(64))
            {
                var w = Iniciar(m, Tipo.Comando);
                w.Write(c.SeqEstado); w.Write((byte)c.Flags); w.Write(c.Pitch); w.Write(c.Yaw); w.Write(c.Roll); w.Write(c.Throttle);
                w.Write(c.PedidoEstagio);
                w.Write(c.Limites.Count);
                foreach (var l in c.Limites) { w.Write(l.Key); w.Write(l.Value); }
                w.Write(c.LoteAtivacao);
                w.Write(c.Ativar.Count);
                foreach (int id in c.Ativar) w.Write(id);
                w.Write(c.Translacao[0]); w.Write(c.Translacao[1]); w.Write(c.Translacao[2]);
                w.Write(c.Bicos.Count);
                foreach (var b in c.Bicos) { w.Write(b.Key); w.Write(b.Value); }
                if (VersaoPar >= 8) w.Write(c.Warp);
                if (VersaoPar >= 11)
                {
                    w.Write(c.GruposLigar.Count);
                    foreach (int g in c.GruposLigar) w.Write(g);
                }
                if (VersaoPar >= 12) w.Write(c.Camera);
                if (VersaoPar >= 13) w.Write(c.DistanciaFisicaKm);
                w.Flush();
                return m.ToArray();
            }
        }

        public static byte[] Codificar(Mensagem msg)
        {
            using (var m = new MemoryStream(64))
            {
                var w = Iniciar(m, Tipo.Mensagem);
                w.Write((byte)msg.Tipo); w.Write(msg.Texto ?? "");
                w.Flush();
                return m.ToArray();
            }
        }

        /// <summary>Validates the header. Returns false for a packet from another protocol or version.</summary>
        public static bool Abrir(byte[] dados, int tamanho, out Tipo tipo, out BinaryReader leitor)
        {
            tipo = 0;
            leitor = null;
            if (dados == null || tamanho < 6) return false;
            var r = new BinaryReader(new MemoryStream(dados, 0, tamanho, false), Encoding.UTF8);
            if (r.ReadUInt32() != Magia) return false;
            byte versao = r.ReadByte();
            if (versao < VersaoMinima || versao > Versao) return false;
            VersaoPar = versao;
            tipo = (Tipo)r.ReadByte();
            leitor = r;
            return true;
        }

        public static Estado LerEstado(BinaryReader r)
        {
            var e = new Estado();
            e.Seq = r.ReadUInt32(); e.TempoJogo = r.ReadDouble(); e.Dt = r.ReadSingle(); e.Flags = (FlagsEstado)r.ReadByte();
            Vetor(r, e.Posicao); Vetor(r, e.Velocidade); Vetor(r, e.VelocidadeSuperficie);
            Vetor(r, e.Direita); Vetor(r, e.Cima); Vetor(r, e.Frente); Vetor(r, e.Omega);
            e.AltitudeMar = r.ReadDouble(); e.AltitudeSolo = r.ReadDouble(); e.Apoastro = r.ReadDouble(); e.Periastro = r.ReadDouble();
            e.TempoAteApoastro = r.ReadDouble(); e.Inclinacao = r.ReadDouble(); e.Massa = r.ReadDouble(); e.EmpuxoAtual = r.ReadDouble();
            e.EmpuxoMaximo = r.ReadDouble(); e.DensidadeAr = r.ReadDouble(); e.Gravidade = r.ReadDouble(); e.Throttle = r.ReadSingle();
            e.EstagioAtual = r.ReadInt32(); e.NumEstagios = r.ReadInt32(); e.PlanetaMassa = r.ReadDouble(); e.PlanetaRaio = r.ReadDouble();
            e.AtmosferaAltura = r.ReadDouble(); e.PlanetaRotacao = r.ReadDouble(); e.AtrasoComando = r.ReadInt32(); e.UltimoEstagioAplicado = r.ReadUInt32();
            e.UltimoLoteAplicado = r.ReadUInt32(); e.Latitude = r.ReadDouble(); e.Longitude = r.ReadDouble();
            e.RcsAtivos = r.ReadInt32(); e.RcsEmpuxo = r.ReadDouble(); e.ArrastoAceleracao = r.ReadDouble();
            if (VersaoPar >= 8) { e.MultiplicadorTempo = r.ReadDouble(); e.EmWarp = r.ReadBoolean(); e.FalhaWarp = r.ReadString(); }
            else { e.MultiplicadorTempo = 1; e.EmWarp = false; e.FalhaWarp = ""; }
            e.RelogioUtcMs = VersaoPar >= 14 ? r.ReadDouble() : double.NaN;
            return e;
        }

        public static List<Motor> LerMotores(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 4096) throw new InvalidDataException("invalid engine count: " + n);
            var lista = new List<Motor>(n);
            for (int i = 0; i < n; i++)
            {
                var x = new Motor();
                x.Id = r.ReadInt32(); x.Comando = r.ReadInt32(); x.Ativo = r.ReadBoolean(); x.Solido = r.ReadBoolean();
                x.EmpuxoAtual = r.ReadSingle(); x.EmpuxoMaximo = r.ReadSingle(); x.RespostaThrottle = r.ReadSingle(); x.VelocidadeGimbal = r.ReadSingle();
                x.GimbalMaximo = r.ReadSingle(); x.ThrottleMinimo = r.ReadSingle(); x.LimiteThrottle = r.ReadSingle();
                x.Posicao[0] = r.ReadSingle(); x.Posicao[1] = r.ReadSingle(); x.Posicao[2] = r.ReadSingle();
                x.VazaoMaxima = r.ReadSingle(); x.CombustivelRestante = r.ReadSingle();
                x.Fonte = VersaoPar >= 10 ? r.ReadInt32() : -1;
                lista.Add(x);
            }
            return lista;
        }

        public static byte[] Codificar(IList<FonteCombustivel> fontes)
        {
            using (var m = new MemoryStream(64 + 48 * fontes.Count))
            {
                var w = Iniciar(m, Tipo.Tanques);
                w.Write(fontes.Count);
                foreach (var f in fontes)
                {
                    w.Write(f.Id); w.Write(f.Tipo ?? ""); w.Write(f.Massa); w.Write(f.Capacidade);
                    w.Write(f.Pecas.Count);
                    foreach (int id in f.Pecas) w.Write(id);
                }
                w.Flush();
                return m.ToArray();
            }
        }

        public static List<FonteCombustivel> LerTanques(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 4096) throw new InvalidDataException("invalid fuel source count: " + n);
            var lista = new List<FonteCombustivel>(n);
            for (int i = 0; i < n; i++)
            {
                var f = new FonteCombustivel { Id = r.ReadInt32(), Tipo = r.ReadString(), Massa = r.ReadDouble(), Capacidade = r.ReadDouble() };
                int np = r.ReadInt32();
                if (np < 0 || np > 20000) throw new InvalidDataException("invalid tank count: " + np);
                for (int k = 0; k < np; k++) f.Pecas.Add(r.ReadInt32());
                lista.Add(f);
            }
            return lista;
        }

        public static Comando LerComando(BinaryReader r)
        {
            var c = new Comando();
            c.SeqEstado = r.ReadUInt32(); c.Flags = (FlagsComando)r.ReadByte();
            c.Pitch = r.ReadSingle(); c.Yaw = r.ReadSingle(); c.Roll = r.ReadSingle(); c.Throttle = r.ReadSingle();
            c.PedidoEstagio = r.ReadUInt32();
            int n = r.ReadInt32();
            if (n < 0 || n > 4096) throw new InvalidDataException("invalid limit count: " + n);
            for (int i = 0; i < n; i++) c.Limites.Add(new KeyValuePair<int, float>(r.ReadInt32(), r.ReadSingle()));
            c.LoteAtivacao = r.ReadUInt32();
            n = r.ReadInt32();
            if (n < 0 || n > 20000) throw new InvalidDataException("invalid activation part count: " + n);
            for (int i = 0; i < n; i++) c.Ativar.Add(r.ReadInt32());
            c.Translacao[0] = r.ReadSingle(); c.Translacao[1] = r.ReadSingle(); c.Translacao[2] = r.ReadSingle();
            n = r.ReadInt32();
            if (n < 0 || n > 4096) throw new InvalidDataException("invalid nozzle count: " + n);
            for (int i = 0; i < n; i++) c.Bicos.Add(new KeyValuePair<int, float>(r.ReadInt32(), r.ReadSingle()));
            c.Warp = VersaoPar >= 8 ? r.ReadDouble() : 0;
            if (VersaoPar >= 11)
            {
                n = r.ReadInt32();
                if (n < 0 || n > 10) throw new InvalidDataException("invalid action group count: " + n);
                for (int i = 0; i < n; i++) c.GruposLigar.Add(r.ReadInt32());
            }
            c.Camera = VersaoPar >= 12 ? r.ReadInt32() : 0;
            c.DistanciaFisicaKm = VersaoPar >= 13 ? r.ReadInt32() : 0;
            return c;
        }

        public static byte[] Codificar(Arquivo a)
        {
            using (var m = new MemoryStream(a.Dados.Length + 64))
            {
                var w = Iniciar(m, Tipo.Arquivo);
                w.Write(a.Nome ?? ""); w.Write(a.Id); w.Write(a.Total); w.Write(a.Indice);
                w.Write(a.Dados.Length); w.Write(a.Dados);
                w.Flush();
                return m.ToArray();
            }
        }

        public static Arquivo LerArquivo(BinaryReader r)
        {
            var a = new Arquivo { Nome = r.ReadString(), Id = r.ReadUInt32(), Total = r.ReadUInt16(), Indice = r.ReadUInt16() };
            int n = r.ReadInt32();
            if (n < 0 || n > 65000) throw new InvalidDataException("invalid file chunk: " + n);
            a.Dados = r.ReadBytes(n);
            return a;
        }

        /// <summary>Cuts already-compressed bytes into Arquivo packets.</summary>
        public static List<byte[]> Fatiar(string nome, uint id, byte[] dados)
        {
            int total = Math.Max(1, (dados.Length + Arquivo.TamanhoPedaco - 1) / Arquivo.TamanhoPedaco);
            var pacotes = new List<byte[]>(total);
            for (int i = 0; i < total; i++)
            {
                int ini = i * Arquivo.TamanhoPedaco;
                int n = Math.Min(Arquivo.TamanhoPedaco, dados.Length - ini);
                var pedaco = new byte[Math.Max(0, n)];
                if (n > 0) Buffer.BlockCopy(dados, ini, pedaco, 0, n);
                pacotes.Add(Codificar(new Arquivo { Nome = nome, Id = id, Total = (ushort)total, Indice = (ushort)i, Dados = pedaco }));
            }
            return pacotes;
        }

        public static Mensagem LerMensagem(BinaryReader r) => new Mensagem { Tipo = (TipoMensagem)r.ReadByte(), Texto = r.ReadString() };
    }
}
