// Protocol reference through the mod's own Pacotes.cs.
//   gerar <folder>       writes packets encoded by C# (.bin) and the source values (.json)
//   ler <file.bin>       decodes a packet (Comando, Mensagem, Ola) and writes the values as JSON to stdout
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using JunoControl2.Protocolo;

static class Programa
{
    static readonly JsonSerializerOptions Json = new JsonSerializerOptions
    {
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        WriteIndented = true,
    };

    static int Main(string[] a)
    {
        if (a.Length == 2 && a[0] == "gerar") { Gerar(a[1]); return 0; }
        if (a.Length == 2 && a[0] == "ler") { Ler(a[1]); return 0; }
        Console.Error.WriteLine("uso: gerar <pasta> | ler <arquivo.bin>");
        return 2;
    }

    static void Gravar(string pasta, string nome, byte[] pacote, object valores)
    {
        File.WriteAllBytes(Path.Combine(pasta, nome + ".bin"), pacote);
        File.WriteAllText(Path.Combine(pasta, nome + ".json"), JsonSerializer.Serialize(valores, Json));
    }

    static Estado ExemploEstado()
    {
        return new Estado
        {
            Seq = 123456, TempoJogo = 98765.4321, Dt = 0.02f, Flags = FlagsEstado.NoSolo | FlagsEstado.ComandoExterno,
            Posicao = new[] { 1.5e6, -2.25e6, 3.125e5 }, Velocidade = new[] { 7800.5, -12.25, 3.0 },
            VelocidadeSuperficie = new[] { 7400.0, 1.0, -2.0 }, Direita = new[] { 1.0, 0, 0 }, Cima = new[] { 0, 1.0, 0 },
            Frente = new[] { 0, 0, 1.0 }, Omega = new[] { 0.01, -0.02, 0.03 },
            AltitudeMar = 120345.6, AltitudeSolo = 120001.2, Apoastro = 200000, Periastro = -500000, TempoAteApoastro = 312.5,
            Inclinacao = 0.497, Massa = 523456.7, EmpuxoAtual = 7.6e6, EmpuxoMaximo = 8.2e6, DensidadeAr = 0.0123,
            Gravidade = 9.5, Throttle = 0.875f, EstagioAtual = 1, NumEstagios = 4, PlanetaMassa = 5.97e24, PlanetaRaio = 6371000,
            AtmosferaAltura = 140000, PlanetaRotacao = 7.292e-5, AtrasoComando = 2, UltimoEstagioAplicado = 3,
            UltimoLoteAplicado = 7, Latitude = 28.5, Longitude = -80.6, RcsAtivos = 1, RcsEmpuxo = 440.5,
            ArrastoAceleracao = 1.25, MultiplicadorTempo = 10, EmWarp = true, FalhaWarp = "atmosfera: não é possível acelerar",
            RelogioUtcMs = 1796400000123.0,
        };
    }

    static void Gerar(string pasta)
    {
        Directory.CreateDirectory(pasta);
        var e = ExemploEstado();
        foreach (byte v in new byte[] { 14, 13, 8, 7 })
        {
            Pacote.VersaoPar = v;
            Gravar(pasta, "estado_v" + v, Pacote.Codificar(e), e);
        }

        var motores = new List<Motor>
        {
            new Motor { Id = 12, Comando = 1, Ativo = true, Solido = false, EmpuxoAtual = 1.1e6f, EmpuxoMaximo = 1.2e6f,
                RespostaThrottle = 2.5f, VelocidadeGimbal = 4f, GimbalMaximo = 6.5f, ThrottleMinimo = 0.4f, LimiteThrottle = 1f,
                VazaoMaxima = 400.25f, CombustivelRestante = 123456.5f, Fonte = 3, Posicao = new[] { 0.5f, -1.25f, -30f } },
            new Motor { Id = 40, Comando = -1, Ativo = false, Solido = true, EmpuxoAtual = 0, EmpuxoMaximo = 2e6f,
                RespostaThrottle = 100f, VelocidadeGimbal = 0, GimbalMaximo = 0, ThrottleMinimo = 1f, LimiteThrottle = 1f,
                VazaoMaxima = 800f, CombustivelRestante = 50000f, Fonte = -1, Posicao = new[] { 2f, 0f, -28f } },
        };
        foreach (byte v in new byte[] { 14, 9 })
        {
            Pacote.VersaoPar = v;
            Gravar(pasta, "motores_v" + v, Pacote.Codificar(motores), motores);
        }

        Pacote.VersaoPar = 14;
        var fontes = new List<FonteCombustivel>
        {
            new FonteCombustivel { Id = 3, Tipo = "LOX/RP1", Massa = 400000.5, Capacidade = 410000, Pecas = new List<int> { 5, 6, 7 } },
            new FonteCombustivel { Id = 9, Tipo = "Monopropellant", Massa = 120, Capacidade = 150, Pecas = new List<int>() },
        };
        Gravar(pasta, "tanques", Pacote.Codificar(fontes), fontes);

        var msg = new Mensagem { Tipo = TipoMensagem.Pedido, Texto = "orbita 200 28.5 çã" };
        Gravar(pasta, "mensagem", Pacote.Codificar(msg), msg);
        Gravar(pasta, "ola", Pacote.Ola(), new object());

        var c = new Comando
        {
            SeqEstado = 123450, Flags = FlagsComando.Atitude | FlagsComando.Throttle | FlagsComando.RcsIndividual,
            Pitch = 0.25f, Yaw = -0.5f, Roll = 0.125f, Throttle = 0.9f, PedidoEstagio = 2, LoteAtivacao = 5,
            Ativar = new List<int> { 10, 11 }, Translacao = new[] { 0.1f, -0.2f, 0.3f }, Warp = 50, GruposLigar = new List<int> { 2, 7 },
            Camera = -2, DistanciaFisicaKm = 25,
        };
        c.Limites.Add(new KeyValuePair<int, float>(12, 0.75f));
        c.Bicos.Add(new KeyValuePair<int, float>(100, 1f));
        c.Bicos.Add(new KeyValuePair<int, float>(101, 0.5f));
        foreach (byte v in new byte[] { 14, 7 })
        {
            Pacote.VersaoPar = v;
            Gravar(pasta, "comando_v" + v, Pacote.Codificar(c), c);
        }

        // Arquivo: 3000 bytes of entropy, gzipped and chunked the way the bridge's file queue does it.
        Pacote.VersaoPar = 14;
        var rnd = new Random(7);
        var bruto = new byte[3000];
        rnd.NextBytes(bruto);
        byte[] gz;
        using (var m = new MemoryStream())
        {
            using (var z = new GZipStream(m, CompressionMode.Compress, true)) z.Write(bruto, 0, bruto.Length);
            gz = m.ToArray();
        }
        var pacotes = Pacote.Fatiar("craft", 0xABCDEF01, gz);
        for (int i = 0; i < pacotes.Count; i++) File.WriteAllBytes(Path.Combine(pasta, "arquivo_" + i + ".bin"), pacotes[i]);
        File.WriteAllBytes(Path.Combine(pasta, "arquivo_bruto.dat"), bruto);
    }

    static void Ler(string arquivo)
    {
        byte[] d = File.ReadAllBytes(arquivo);
        if (!Pacote.Abrir(d, d.Length, out Tipo tipo, out BinaryReader r)) { Console.WriteLine("{\"rejeitado\": true}"); return; }
        object valor = tipo switch
        {
            Tipo.Comando => Pacote.LerComando(r),
            Tipo.Mensagem => Pacote.LerMensagem(r),
            Tipo.Estado => Pacote.LerEstado(r),
            _ => null,
        };
        bool fim = r.BaseStream.Position == r.BaseStream.Length;
        Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["versao"] = (int)Pacote.VersaoPar, ["tipo"] = (int)tipo, ["consumiuTudo"] = fim, ["valor"] = valor,
        }, Json));
    }
}
