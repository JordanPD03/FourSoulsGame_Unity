#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Menú de depuración para pruebas (F1). Solo en el Editor o en builds de desarrollo, y solo en el host (el que manda en la partida):
/// monedas, Loot, vida, daño, bufos/debufos, la próxima tirada y el orden de los mazos.
/// </summary>
public class DebugMenu : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (FindAnyObjectByType<DebugMenu>() != null) return;
        var go = new GameObject("DebugMenu");
        DontDestroyOnLoad(go);
        go.AddComponent<DebugMenu>();
    }

    private bool _open;
    private int _tab;            // 0 jugador, 1 mazos
    private int _playerIdx;
    private int _amount = 1;
    private DeckType _deck = DeckType.Treasure;
    private Vector2 _scroll;
    private string _filter = "";
    private Rect _win = new Rect(20, 60, 520, 720);
    private static readonly string[] Tabs = { "Jugador", "Mazos" };
    private static readonly DeckType[] Decks = { DeckType.Treasure, DeckType.Loot, DeckType.Monster, DeckType.Room };
    private static readonly string[] DeckNames = { "Tesoros", "Loot", "Monstruos", "Habitaciones" };

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F1)) _open = !_open;
    }

    private void OnGUI()
    {
        if (!_open) return;
        GUI.depth = -1000;
        float s = Mathf.Max(1f, Screen.height / 1080f);
        var m = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
        _win = GUI.Window(91337, _win, DrawWindow, "Depuración (F1)");
        GUI.matrix = m;
    }

    private void DrawWindow(int id)
    {
        var gm = GameManager.Instance;
        if (gm == null) { GUILayout.Label("No hay partida."); GUI.DragWindow(); return; }
        if (NetworkPrototypeHelper.IsRemoteClient) { GUILayout.Label("El menú de depuración solo funciona en el host."); GUI.DragWindow(); return; }

        var players = gm.GetAllPlayers();
        if (players == null || players.Count == 0) { GUILayout.Label("Sin jugadores."); GUI.DragWindow(); return; }
        _playerIdx = Mathf.Clamp(_playerIdx, 0, players.Count - 1);
        var names = new string[players.Count];
        for (int i = 0; i < players.Count; i++) names[i] = players[i] != null ? players[i].playerName : "?";
        GUILayout.Label("Jugador:");
        _playerIdx = GUILayout.SelectionGrid(_playerIdx, names, Mathf.Min(4, names.Length));
        var p = players[_playerIdx];

        GUILayout.BeginHorizontal();
        GUILayout.Label("Cantidad:", GUILayout.Width(70));
        if (GUILayout.Button("-", GUILayout.Width(30))) _amount = Mathf.Max(1, _amount - 1);
        GUILayout.Label(_amount.ToString(), GUILayout.Width(30));
        if (GUILayout.Button("+", GUILayout.Width(30))) _amount = Mathf.Min(99, _amount + 1);
        foreach (int q in new[] { 1, 5, 10 }) if (GUILayout.Button(q.ToString(), GUILayout.Width(36))) _amount = q;
        GUILayout.EndHorizontal();

        _tab = GUILayout.Toolbar(_tab, Tabs);
        if (_tab == 0) DrawPlayerTab(gm, p); else DrawDeckTab(gm, p);
        GUI.DragWindow(new Rect(0, 0, 10000, 22));
    }

    private void DrawPlayerTab(GameManager gm, PlayerData p)
    {
        if (p == null) return;
        int n = _amount;
        GUILayout.Label($"Vida {p.health}/{p.maxHealth} · Ataque {p.attackDamage} · {p.coins}¢ · Mano {p.hand.Count} · Almas {p.souls}");

        Row("Monedas", ($"+{n}¢", () => gm.ChangePlayerCoins(p, n)), ($"-{n}¢", () => gm.ChangePlayerCoins(p, -Mathf.Min(n, p.coins))));
        Row("Loot", ($"Lootear {n}", () => gm.GiveLootCards(p, n)), ($"Descartar {n}", () => gm.DebugDiscardLoot(p, n)));
        Row("Vida", ($"Curar {n}", () => gm.HealPlayer(p, n)), ($"Daño {n}", () => gm.ChangePlayerHealth(p, -n)), ("Matar", () => gm.DebugKill(p)));
        Row("Ataque", ($"+{n} permanente", () => gm.DebugChangeAttack(p, n)), ($"-{n} permanente", () => gm.DebugChangeAttack(p, -n)), ($"+{n} este turno", () => gm.ApplyTarotBuff(p, n, 0, 0)));
        Row("Vida temp.", ($"+{n} este turno", () => gm.ApplyTarotBuff(p, 0, n, 0)));
        Row("Ataques", ($"+{n} ataque(s)", () => gm.GrantExtraAttack(p, n)), ($"+{n} solo al mazo", () => gm.GrantExtraAttack(p, n, true)));
        Row("Tiradas", ($"+{n} a tiradas", () => gm.AddTempRollBonus(p, n)), ($"-{n} a tiradas", () => gm.AddTempRollBonus(p, -n)));
        Row("Defensa", ($"Prevenir {n}", () => gm.AddDamagePrevention(p, n)), ("Escudo (Yum Heart)", () => gm.DebugSetState(p, x => x.damageShield = true)));
        Row("Bufos", ("Loot x2", () => gm.DebugSetState(p, x => x.doubleLootStacks = Mathf.Min(3, x.doubleLootStacks + 1))),
                     ("Loot ilimitado", () => gm.DebugSetState(p, x => x.unlimitedLootPlays = true)),
                     ($"+{n} jugada de Loot", () => gm.DebugSetState(p, x => x.lootPlaysRemaining += n)));
        Row("Debufos", ($"Debe atacar {n}", () => gm.GrantExtraAttack(p, n, false, true)), ($"Debe atacar al mazo {n}", () => gm.GrantExtraAttack(p, n, true, true)));
        Row("Almas", ("+1 alma (Lost Soul)", () => gm.DebugGiveSoul(p)));
        Row("Objetos", ("Recargar todos", () => gm.DebugRechargeAll(p)), ("Turno extra", () => gm.DebugSetState(p, x => x.extraTurns++)));

        GUILayout.Space(6);
        GUILayout.Label(gm.DebugNextRoll > 0 ? $"Próxima tirada: {gm.DebugNextRoll}" : "Próxima tirada: al azar");
        GUILayout.BeginHorizontal();
        for (int v = 1; v <= 6; v++) if (GUILayout.Button(v.ToString(), GUILayout.Height(28))) gm.DebugNextRoll = v;
        if (GUILayout.Button("Azar", GUILayout.Height(28))) gm.DebugNextRoll = 0;
        GUILayout.EndHorizontal();
    }

    private void DrawDeckTab(GameManager gm, PlayerData p)
    {
        int di = System.Array.IndexOf(Decks, _deck);
        di = GUILayout.Toolbar(Mathf.Max(0, di), DeckNames);
        _deck = Decks[di];
        var deck = gm.DebugDeck(_deck);
        if (deck == null) return;
        GUILayout.BeginHorizontal();
        GUILayout.Label($"{deck.Count} cartas (la primera de la lista es la cima)");
        if (GUILayout.Button("Mezclar", GUILayout.Width(80))) gm.DebugShuffle(_deck);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label("Buscar:", GUILayout.Width(50));
        _filter = GUILayout.TextField(_filter ?? "");
        GUILayout.EndHorizontal();

        // Vista desde la cima hacia abajo
        var view = new List<CardData>(deck);
        if (_deck == DeckType.Treasure) view.Reverse();
        _scroll = GUILayout.BeginScrollView(_scroll);
        for (int i = 0; i < view.Count; i++)
        {
            var c = view[i];
            if (c == null) continue;
            if (!string.IsNullOrEmpty(_filter) && (c.cardName == null || c.cardName.IndexOf(_filter, System.StringComparison.OrdinalIgnoreCase) < 0)) continue;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{i + 1}. {c.cardName}", GUILayout.Width(230));
            if (GUILayout.Button("Cima", GUILayout.Width(52))) gm.DebugMoveToTop(_deck, c);
            if (GUILayout.Button("Fondo", GUILayout.Width(56))) gm.DebugMoveToBottom(_deck, c);
            if ((_deck == DeckType.Treasure || _deck == DeckType.Loot) && GUILayout.Button("Dar", GUILayout.Width(44))) gm.DebugGiveFromDeck(_deck, c, p);
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
    }

    private static void Row(string label, params (string text, System.Action act)[] buttons)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(80));
        foreach (var b in buttons) if (GUILayout.Button(b.text)) b.act?.Invoke();
        GUILayout.EndHorizontal();
    }
}
#endif
