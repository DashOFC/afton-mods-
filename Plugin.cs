using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Hazel;
using UnityEngine;

namespace BoboDaCorte;

[BepInPlugin("evento.bobodacorte", "Evento Ano Novo", "2.0.0")]
[BepInProcess("Among Us.exe")]
public class Plugin : BasePlugin
{
    public override void Load() => new Harmony("evento.bobodacorte").PatchAll();
}

enum Poder { Bobo, Afton, Vampiro, Claude, Xerife, Fotografo, Genio }
record Foto(Vector2 Pos, string Texto);

static class Jogo
{
    public static readonly Dictionary<byte, HashSet<Poder>> Poderes = new();
    public static readonly HashSet<string> Usados = new();      // usos por partida ou por reuniao
    public static readonly HashSet<byte> Vitimas = new(), Protegidos = new(), ComDesejo = new();
    public static readonly Dictionary<byte, int> Desejos = new();
    public static readonly List<Foto> Fotos = new();
    public static readonly List<Action> Depois = new();         // roda apos a reuniao
    public static readonly Queue<(byte, string)> Msgs = new();
    public static byte Afton = 255, Vencedor = 255;
    public static bool Avisado, Encerrado;
    public static float Espera, Fila, Fim;

    public static bool SouHost => AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;

    public static List<PlayerControl> Todos()
    {
        var l = new List<PlayerControl>();
        var a = PlayerControl.AllPlayerControls;
        for (int i = 0; i < a.Count; i++)
            if (a[i].Data != null && !a[i].Data.Disconnected) l.Add(a[i]);
        return l;
    }
    public static PlayerControl Por(byte id) => Todos().FirstOrDefault(p => p.PlayerId == id);
    public static PlayerControl Por(string nome) => Todos().FirstOrDefault(p =>
        string.Equals(p.Data.PlayerName.Trim(), nome.Trim(), StringComparison.OrdinalIgnoreCase));
    public static bool Imp(PlayerControl p) => p.Data.Role != null && p.Data.Role.IsImpostor;
    public static bool Tem(PlayerControl p, Poder x) => Poderes.TryGetValue(p.PlayerId, out var h) && h.Contains(x);
    public static void Msg(PlayerControl p, string t) => Msgs.Enqueue((p.PlayerId, t));

    public static void Matar(PlayerControl p) => Depois.Add(() =>
    {
        if (p != null && !p.Data.IsDead && !Protegidos.Remove(p.PlayerId)) p.RpcMurderPlayer(p, true);
    });

    public static void Novo()
    {
        Poderes.Clear(); Usados.Clear(); Vitimas.Clear(); Protegidos.Clear(); ComDesejo.Clear();
        Desejos.Clear(); Fotos.Clear(); Depois.Clear(); Msgs.Clear();
        Afton = Vencedor = 255; Avisado = Encerrado = false; Espera = Fila = Fim = 0;
    }

    public static string Ajuda(Poder p) => p switch
    {
        Poder.Bobo => "BOBO: seja expulso para vencer.",
        Poder.Afton => "WILIAN AFTON: /cmd massacre nome1, nome2 (ate 5, uma vez).",
        Poder.Vampiro => "VAMPIRO: /cmd sangue (apaga as luzes) e /cmd roubar nome.",
        Poder.Claude => "CLAUDE: termine as tasks e use /cmd descobrir.",
        Poder.Xerife => "XERIFE: /cmd atirar nome. Se errar, voce morre.",
        Poder.Fotografo => "FOTOGRAFO: /cmd tirar nome (foto 10s apos a reuniao).",
        _ => "GENIO: /cmd oferecer nome. Venca se alguem gastar 3 desejos."
    };

    public static void Sortear()
    {
        Novo();
        var imps = Todos().Where(Imp).OrderBy(_ => Guid.NewGuid()).ToList();
        var crew = Todos().Where(p => !Imp(p)).OrderBy(_ => Guid.NewGuid()).ToList();
        void Dar(List<PlayerControl> l, Poder x)
        {
            if (l.Count == 0) return;
            Poderes[l[0].PlayerId] = new HashSet<Poder> { x };
            if (x == Poder.Afton) Afton = l[0].PlayerId;
            l.RemoveAt(0);
        }
        Dar(imps, Poder.Afton); Dar(imps, Poder.Vampiro);
        foreach (var x in new[] { Poder.Xerife, Poder.Claude, Poder.Fotografo, Poder.Genio, Poder.Bobo }) Dar(crew, x);
    }

    public static void Comando(PlayerControl p, string linha)
    {
        var s = linha.Split(' ', 2);
        string c = s[0].ToLower(), arg = s.Length > 1 ? s[1].Trim() : "";
        bool vivo = !p.Data.IsDead;
        var alvo = Por(arg);
        bool alvoOk = alvo != null && !alvo.Data.IsDead && alvo != p;

        if (c == "foto")
        {
            if (!int.TryParse(arg, out int n) || n < 1 || n > Fotos.Count) { Msg(p, "Foto nao existe."); return; }
            var f = Fotos[n - 1];
            Msg(p, f.Texto);
            if (vivo) Depois.Add(() => p.NetTransform.RpcSnapTo(f.Pos));
            return;
        }
        if (c == "vingar")
        {
            var a = Por(Afton);
            if (!vivo && Vitimas.Contains(p.PlayerId) && a != null && Usados.Add("vingar"))
            { Matar(a); Msg(p, "Vinganca marcada."); }
            return;
        }
        if (!vivo || MeetingHud.Instance == null) return;

        if (c == "massacre" && Tem(p, Poder.Afton))
        {
            var vivos = Todos().Where(x => !x.Data.IsDead).ToList();
            // nunca mata tanto a ponto de encerrar a partida
            int max = Math.Min(5, vivos.Count(x => !Imp(x)) - vivos.Count(Imp) - 1);
            var lista = arg.Split(',').Select(Por).Where(x => x != null && !x.Data.IsDead && !Imp(x))
                .Distinct().Take(Math.Max(0, max)).ToList();
            if (lista.Count == 0 || !Usados.Add("massacre")) { Msg(p, "Nao da para usar."); return; }
            foreach (var v in lista) { Vitimas.Add(v.PlayerId); Matar(v); Msg(v, "Afton te pegou. Morto, use /cmd vingar."); }
            Msg(p, $"{lista.Count} vitimas no fim da reuniao.");
        }
        else if (c == "atirar" && Tem(p, Poder.Xerife) && alvoOk && Usados.Add("tiro" + p.PlayerId))
        {
            Matar(Imp(alvo) || Tem(alvo, Poder.Genio) || Tem(alvo, Poder.Bobo) ? alvo : p);
            Msg(p, "Tiro dado. Resultado no fim da reuniao.");
        }
        else if (c == "sangue" && Tem(p, Poder.Vampiro) && Usados.Add("sangue"))
        {
            Depois.Add(() => { for (byte i = 0; i < 5; i++) ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Electrical, i); });
            Msg(p, "Onda de sangue apos a reuniao.");
        }
        else if (c == "roubar" && Tem(p, Poder.Vampiro) && alvoOk && !Usados.Contains("roubo"))
        {
            if (!Poderes.TryGetValue(alvo.PlayerId, out var h) || h.Count == 0) { Msg(p, "Essa pessoa nao tem poder."); return; }
            Usados.Add("roubo");
            foreach (var x in h) { Poderes[p.PlayerId].Add(x); Msg(p, Ajuda(x)); if (x == Poder.Afton) Afton = p.PlayerId; }
            h.Clear();
            Msg(alvo, "Seu poder foi roubado.");
        }
        else if (c == "descobrir" && Tem(p, Poder.Claude))
        {
            var t = p.Data.Tasks;
            for (int i = 0; i < t.Count; i++)
                if (!t[i].Complete) { Msg(p, "Termine todas as tasks."); return; }
            Msg(p, "Impostores: " + string.Join(", ", Todos().Where(Imp).Select(x => x.Data.PlayerName)));
        }
        else if (c == "tirar" && Tem(p, Poder.Fotografo) && alvoOk)
        {
            if (Fotos.Count >= 10 || !Usados.Add("tirar")) { Msg(p, "Sem fotos agora."); return; }
            Depois.Add(() => Fim = 10f);
            pendente = (p.PlayerId, alvo.PlayerId);
        }
        else if (c == "oferecer" && Tem(p, Poder.Genio) && alvoOk && Usados.Add("oferta"))
        {
            ComDesejo.Add(alvo.PlayerId);
            Msg(alvo, "Um Genio te oferece 1 desejo: /cmd papel nome, /cmd matar nome ou /cmd proteger");
        }
        else if ((c == "proteger" || (c is "papel" or "matar") && alvoOk) && ComDesejo.Remove(p.PlayerId))
        {
            if (c == "proteger") { Protegidos.Add(p.PlayerId); Msg(p, "Protegido contra 1 poder."); }
            else if (c == "matar") Matar(alvo);
            else Msg(p, alvo.Data.PlayerName + (Imp(alvo) ? " e impostor." : " nao e impostor."));
            Desejos[p.PlayerId] = Desejos.GetValueOrDefault(p.PlayerId) + 1;
            var g = Todos().FirstOrDefault(x => Tem(x, Poder.Genio) && !x.Data.IsDead);
            if (Desejos[p.PlayerId] >= 3 && g != null) Vencedor = g.PlayerId;
        }
    }

    static (byte, byte) pendente;

    public static void Fotografar()
    {
        var a = Por(pendente.Item2);
        var f = Por(pendente.Item1);
        if (a == null || f == null) return;
        var pos = a.GetTruePosition();
        string sala = "corredor";
        foreach (var r in ShipStatus.Instance.AllRooms)
            if (r.roomArea != null && r.roomArea.OverlapPoint(pos)) sala = r.RoomId.ToString();
        var perto = Todos().Where(x => Vector2.Distance(x.GetTruePosition(), pos) < 3f)
            .Select(x => x.Data.PlayerName + (x.Data.IsDead ? " (morto)" : ""));
        Fotos.Add(new Foto(pos, $"Foto {Fotos.Count + 1}: {sala}. Aparecem: {string.Join(", ", perto)}"));
        Msg(f, $"Foto {Fotos.Count} salva.");
    }

    public static void Atualizar(float dt)
    {
        if (!SouHost || ShipStatus.Instance == null) return;

        Fila -= dt;
        if (Fila <= 0 && Msgs.Count > 0)
        {
            Fila = 1.2f;
            var (id, t) = Msgs.Dequeue();
            var p = Por(id);
            if (p == PlayerControl.LocalPlayer) DestroyableSingleton<HudManager>.Instance.Chat.AddChat(p, t);
            else if (p != null)
            {
                var w = AmongUsClient.Instance.StartRpcImmediately(p.NetId, (byte)RpcCalls.SendChat, SendOption.Reliable, p.OwnerId);
                w.Write(t);
                AmongUsClient.Instance.FinishRpcImmediately(w);
            }
        }

        if (MeetingHud.Instance != null || ExileController.Instance != null) return;

        if (Vencedor != 255)
        {
            if (Encerrado) return;
            if (Espera == 0)
                foreach (var p in Todos())
                    p.RpcSetRole(p.PlayerId == Vencedor ? RoleTypes.ImpostorGhost : RoleTypes.CrewmateGhost, true);
            Espera += dt;
            if (Espera < 1f) return;
            Encerrado = true;
            GameManager.Instance.RpcEndGame(GameOverReason.ImpostorsByVote, false);
            return;
        }

        if (Fim > 0 && (Fim -= dt) <= 0) Fotografar();

        if (Depois.Count > 0)
        {
            var acoes = Depois.ToList();
            Depois.Clear();
            foreach (var a in acoes) a();
        }
    }
}

[HarmonyPatch(typeof(Constants), nameof(Constants.GetBroadcastVersion))]
static class VersaoPatch
{
    static void Postfix(ref int __result)
    {
        if (AmongUsClient.Instance != null && AmongUsClient.Instance.NetworkMode == NetworkModes.OnlineGame)
            __result += 25;
    }
}

[HarmonyPatch(typeof(Constants), nameof(Constants.IsVersionModded))]
static class ModdedPatch { static void Postfix(ref bool __result) => __result = true; }

[HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate))]
static class SeloPatch { static void Postfix(ModManager __instance) => __instance.ShowModStamp(); }

[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy))]
static class SorteioPatch { static void Postfix() { if (Jogo.SouHost) Jogo.Sortear(); } }

[HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
static class ReuniaoPatch
{
    static void Postfix()
    {
        if (!Jogo.SouHost) return;
        Jogo.Usados.Remove("oferta"); Jogo.Usados.Remove("tirar");
        Jogo.Usados.RemoveWhere(u => u.StartsWith("tiro"));
        if (Jogo.Avisado) return;
        Jogo.Avisado = true;
        foreach (var par in Jogo.Poderes)
        {
            var p = Jogo.Por(par.Key);
            if (p != null) foreach (var x in par.Value) Jogo.Msg(p, Jogo.Ajuda(x));
        }
    }
}

[HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat))]
static class ChatPatch
{
    static void Prefix(PlayerControl sourcePlayer, string chatText)
    {
        if (!Jogo.SouHost || ShipStatus.Instance == null || sourcePlayer == null) return;
        if (chatText.StartsWith("/cmd ", StringComparison.OrdinalIgnoreCase))
            Jogo.Comando(sourcePlayer, chatText.Substring(5).Trim());
    }
}

[HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.RpcVotingComplete))]
static class VotacaoPatch
{
    static void Prefix([HarmonyArgument(1)] NetworkedPlayerInfo expulso)
    {
        if (!Jogo.SouHost || expulso == null) return;
        var p = Jogo.Por(expulso.PlayerId);
        if (p != null && Jogo.Tem(p, Poder.Bobo)) Jogo.Vencedor = p.PlayerId;
    }
}

[HarmonyPatch(typeof(LogicGameFlowNormal), nameof(LogicGameFlowNormal.CheckEndCriteria))]
static class FimPatch { static bool Prefix() => !Jogo.SouHost || Jogo.Vencedor == 255; }

[HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
static class UpdatePatch { static void Postfix() => Jogo.Atualizar(Time.deltaTime); }
