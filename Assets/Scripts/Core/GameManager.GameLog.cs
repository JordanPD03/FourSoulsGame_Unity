using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Chat de la partida: registro de lo que pasa (turnos, cartas, tiradas, daño, monedas, almas...) + mensajes de los jugadores +
/// dar monedas a otro jugador en cualquier momento. El registro lo arma el servidor (u offline) y se refleja en los clientes.
/// </summary>
public partial class GameManager
{
    /// <summary>Línea del registro (texto con formato TMP). Se dispara en el servidor y, por red, en los clientes.</summary>
    public event Action<string> OnGameLog;
    /// <summary>Mensaje de un jugador (índice, texto ya saneado). En todos los procesos.</summary>
    public event Action<int, string> OnChatMessage;
    /// <summary>Cliente: llegó el historial completo del servidor (el chat se vuelve a dibujar entero).</summary>
    public event Action OnChatHistoryReset;

    /// <summary>Entrada del chat: registro (playerIndex = -1) o mensaje de un jugador.</summary>
    public struct ChatEntry { public int player; public string text; }
    private readonly List<ChatEntry> _chatHistory = new List<ChatEntry>();
    public IReadOnlyList<ChatEntry> ChatHistory => _chatHistory;
    private const int ChatHistoryMax = 250;

    private void AppendChatHistory(int player, string text)
    {
        _chatHistory.Add(new ChatEntry { player = player, text = text });
        if (_chatHistory.Count > ChatHistoryMax) _chatHistory.RemoveRange(0, _chatHistory.Count - ChatHistoryMax);
    }

    /// <summary>Cliente: reemplaza el historial por el del servidor (lo que pasó antes de que este cliente estuviera listo también se ve).</summary>
    internal void Network_SetChatHistory(int[] players, string[] texts, bool first)
    {
        if (first) _chatHistory.Clear();
        int n = Mathf.Min(players != null ? players.Length : 0, texts != null ? texts.Length : 0);
        for (int i = 0; i < n; i++) AppendChatHistory(players[i], texts[i]);
        OnChatHistoryReset?.Invoke();
    }

    internal static readonly string[] PlayerLogColors = { "#ff6b6b", "#6bb6ff", "#7ee07e", "#ffd25e", "#d08bff", "#ff9f5e" };
    private readonly Dictionary<int, int> _logHealth = new Dictionary<int, int>();
    private readonly Dictionary<int, int> _logCoins = new Dictionary<int, int>();
    private bool _gameLogInit;
    private int _logSuppressDeltas; // dar monedas: ya tiene su propia línea

    internal static string LogName(PlayerData p)
    {
        if (p == null) return "?";
        string c = PlayerLogColors[Mathf.Abs(p.playerId) % PlayerLogColors.Length];
        return $"<color={c}><b>{Sanitize(p.playerName)}</b></color>";
    }

    private static string LogCard(CardData c) => c == null ? "?" : $"<color=#f2e3b3>{Sanitize(CleanCardName(c.cardName))}</color>";

    /// <summary>Nombre para mostrar: sin el número de copia del asset ("Four Pennys 7" → "Four Pennys").</summary>
    internal static string CleanCardName(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        return System.Text.RegularExpressions.Regex.Replace(name, @"\s+\d+$", "");
    }

    /// <summary>Quita etiquetas de formato del texto de un jugador (no puede cambiar colores ni tamaños del chat).</summary>
    internal static string Sanitize(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = System.Text.RegularExpressions.Regex.Replace(s, "</?noparse>", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return "<noparse>" + s + "</noparse>";
    }

    /// <summary>Servidor/offline: agrega una línea al registro de todos.</summary>
    internal void LogGame(string line)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || string.IsNullOrEmpty(line)) return;
        AppendChatHistory(-1, line);
        OnGameLog?.Invoke(line);
    }

    internal void Network_MirrorGameLog(string line) { AppendChatHistory(-1, line); OnGameLog?.Invoke(line); }
    internal void Network_MirrorChat(int playerIndex, string text) { AppendChatHistory(playerIndex, text); OnChatMessage?.Invoke(playerIndex, text); }

    private void InitGameLog()
    {
        if (_gameLogInit) return;
        _gameLogInit = true;
        OnPlayerTurnChanged += i =>
        {
            SeedLogTrackers();
            var p = GetPlayer(i);
            if (p != null) LogGame($"<color=#aaaaaa>-----</color> Turno de {LogName(p)} <color=#aaaaaa>-----</color>");
        };
        OnChainLinkAdded += (l, _) => LogChainLink(l);
        OnChainLinkCancelled += l => { if (l != null) LogGame($"<color=#ff8080>Cancelado:</color> {DescribeLinkShort(l)}"); };
        OnChainRollChanged += (id, v, reroll) => LogGame(reroll ? $"Se volvió a tirar: <b>{v}</b>" : $"La tirada cambió a <b>{v}</b>");
        OnPlayerHealthChanged += (p, hp) => LogDelta(_logHealth, p, hp, d => d < 0 ? $"{LogName(p)} recibe {-d} de daño (<color=#ff6b6b>vida {hp}</color>)" : $"{LogName(p)} se cura {d} (<color=#ff6b6b>vida {hp}</color>)");
        OnPlayerCoinsChanged += (p, c) => LogDelta(_logCoins, p, c, d => d > 0 ? $"{LogName(p)} gana {d}¢ (<color=#ffd25e>{c}¢</color>)" : $"{LogName(p)} pierde {-d}¢ (<color=#ffd25e>{c}¢</color>)");
        OnPlayerDied += p => LogGame($"{LogName(p)} <color=#ff5050>murió</color>");
        OnSoulCollected += (p, c) => LogGame($"{LogName(p)} gana el alma {LogCard(c)}");
        OnTreasurePurchased += (p, c, _) => LogGame($"{LogName(p)} compró {LogCard(c)}");
        OnItemGained += (p, c) => LogGame($"{LogName(p)} gana {LogCard(c)}");
        OnCombatStarted += (p, s) => { var m = s != null ? s.CurrentMonster : null; if (p != null && m != null) LogGame($"{LogName(p)} ataca a {LogCard(m)}"); };
        OnRoomChanged += (o, n, init) => { if (n != null) LogGame($"Habitación: {LogCard(n)}"); };
        OnPlayerWon += p => LogGame($"<color=#ffd25e><b>{Sanitize(p != null ? p.playerName : "?")} ganó la partida</b></color>");
    }

    private void SeedLogTrackers()
    {
        foreach (var p in players)
        {
            if (p == null) continue;
            if (!_logHealth.ContainsKey(p.playerId)) _logHealth[p.playerId] = p.health;
            if (!_logCoins.ContainsKey(p.playerId)) _logCoins[p.playerId] = p.coins;
        }
    }

    private void LogDelta(Dictionary<int, int> d, PlayerData p, int now, Func<int, string> text)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null) return;
        bool had = d.TryGetValue(p.playerId, out var before);
        d[p.playerId] = now;
        if (!had || before == now || _logSuppressDeltas > 0) return;
        LogGame(text(now - before));
    }

    /// <summary>Daño o muerte prevenidos / reducidos (Holy Card, Infamy, Placenta, Dagaz...): para saber en el chat cómo ocurrió.</summary>
    internal void LogPrevention(string text) { if (!string.IsNullOrEmpty(text)) LogGame($"<color=#9fe3ff>{text}</color>"); }
    private static string LogCardName(string name) => $"<color=#f2e3b3>{Sanitize(name)}</color>";

    /// <summary>Chat: un monstruo recibió daño (con su vida restante).</summary>
    internal void LogMonsterDamaged(CardData m, int dmg)
    {
        if (m == null || dmg <= 0) return;
        LogGame($"{LogCard(m)} recibe {dmg} de daño (<color=#ff6b6b>vida {Mathf.Max(0, m.health)}</color>)");
    }

    internal void LogMonsterDied(CardData m) { if (m != null) LogGame($"Murió {LogCard(m)}"); }

    private string DescribeLinkShort(ChainLink l)
    {
        if (l.kind == ChainLinkKind.Roll) return $"tirada de {LogName(l.owner)} ({l.rollValue})";
        return l.card != null ? $"{LogCard(l.card)} de {LogName(l.owner)}" : Sanitize(l.label);
    }

    private void LogChainLink(ChainLink l)
    {
        if (l == null || NetworkPrototypeHelper.IsRemoteClient) return;
        switch (l.kind)
        {
            case ChainLinkKind.Roll:
                string para = l.sourceCard != null ? $" para {LogCard(l.sourceCard)}" : "";
                LogGame($"{LogName(l.owner)} tiró un <b>{l.rollValue}</b>{para}");
                break;
            case ChainLinkKind.Loot:
                LogGame($"{LogName(l.owner)} jugó {LogCard(l.card)}");
                break;
            case ChainLinkKind.ItemAbility:
                LogGame($"{LogName(l.owner)} activó {LogCard(l.card)}{LinkDetail(l)}");
                break;
            default:
                LogGame(l.card != null ? $"{LogCard(l.card)}{LinkDetail(l)}" : Sanitize(l.label));
                break;
        }
    }

    /// <summary>": texto" del eslabón sin repetir el nombre de la carta.</summary>
    private static string LinkDetail(ChainLink l)
    {
        if (string.IsNullOrEmpty(l.label)) return "";
        string s = l.label;
        if (l.card != null && s.StartsWith(l.card.cardName)) s = s.Substring(l.card.cardName.Length).TrimStart(':', ' ');
        return string.IsNullOrEmpty(s) ? "" : $": {Sanitize(s)}";
    }

    // ---------------------------------------------------------------- Chat de jugadores / dar monedas

    /// <summary>Jugador de este proceso (red: el local; offline: el del turno).</summary>
    public PlayerData LocalChatPlayer()
    {
        var b = NetworkGameBridge.Instance;
        if (b != null && b.LocalPlayerIndex >= 0) return GetPlayer(b.LocalPlayerIndex);
        return GetCurrentPlayer();
    }

    /// <summary>UI: enviar un mensaje al chat.</summary>
    public void RequestSendChat(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        if (text.Length > 200) text = text.Substring(0, 200);
        var b = NetworkGameBridge.Instance;
        if (b != null && b.IsSpawned && b.LocalPlayerIndex >= 0) { b.SendChatServerRpc(text); return; }
        var me = LocalChatPlayer();
        if (me != null) ServerBroadcastChat(me, text);
    }

    /// <summary>Servidor/offline: reparte el mensaje (ya validado el remitente).</summary>
    internal void ServerBroadcastChat(PlayerData from, string text)
    {
        if (from == null) return;
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        if (text.Length > 200) text = text.Substring(0, 200);
        text = Sanitize(text);
        var b = NetworkGameBridge.Instance;
        if (b != null && b.IsSpawned && b.IsServer) b.BroadcastChat(from.playerId, text); // el ClientRpc también corre en el host
        else Network_MirrorChat(from.playerId, text); // offline: mismo camino (historial + aviso)
    }

    /// <summary>UI: dar 'amount' monedas a 'to'. En cualquier momento (también durante la cadena o un efecto).</summary>
    public void RequestGiveCoins(PlayerData to, int amount)
    {
        if (to == null || amount <= 0) return;
        var b = NetworkGameBridge.Instance;
        if (b != null && b.IsSpawned && b.LocalPlayerIndex >= 0 && NetworkPrototypeHelper.IsRemoteClient) { b.GiveCoinsServerRpc(to.playerId, amount); return; }
        GiveCoins(LocalChatPlayer(), to, amount);
    }

    /// <summary>Servidor/offline: 'from' le da monedas a 'to'.</summary>
    private int _giftingCoins; // dando monedas por el chat

    internal void GiveCoins(PlayerData from, PlayerData to, int amount)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || from == null || to == null || from == to) return;
        int n = Mathf.Min(amount, from.coins);
        if (n <= 0) return;
        _logSuppressDeltas++;
        // Regalo por el chat: no es "ganar ¢" para los efectos (Counterfeit Penny, Poker Chip, Equality...). Bum-Bo! sí las convierte en niveles.
        _suppressCoinTriggers++; _giftingCoins++;
        try { TransferCoins(from, to, n); }
        finally { _logSuppressDeltas--; _suppressCoinTriggers = Mathf.Max(0, _suppressCoinTriggers - 1); _giftingCoins = Mathf.Max(0, _giftingCoins - 1); }
        LogGame($"{LogName(from)} le dio <b>{n}¢</b> a {LogName(to)}");
        NotifyCoinsGivenForSocialGoals(n); // Social Goals: meta 3
    }
}
