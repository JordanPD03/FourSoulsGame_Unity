using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote M: Divorce Papers, Abaddon, Athame, 20/20 (RollUpToEffect) y 1-Up!.</summary>
public partial class GameManager
{
    internal const int KindDivorcePlayer = 78; // Divorce Papers: otro jugador (tablero)
    internal const int KindAthamePlayer = 79;  // Athame: jugador que descarta 2 (tablero)
    internal const int KindDivorceItem = 80;   // Divorce Papers: objeto que da quien perdió (tablero)

    internal bool HasPlayerWithLoot()
    {
        if (players == null) return false;
        foreach (var o in players) if (o != null && LootInHand(o).Count > 0) return true;
        return false;
    }

    // ---------------------------------------------------------------- Divorce Papers

    /// <summary>Destruye Divorce Papers; si lo hace, elige otro jugador: te da la mitad de sus ¢ y de sus cartas de Loot (redondeado abajo) y luego un objeto no eterno.</summary>
    internal void BeginDivorcePapers(PlayerData p, CardData papers)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (papers != null && (p.activeItems.Contains(papers) || p.passiveItems.Contains(papers))) DiscardOwnedItem(p, papers);
        else if (papers != null) { Debug.Log("[Divorce Papers] Ya no está en juego: no se destruyó, no hay efecto"); return; }
        var others = new List<PlayerData>();
        foreach (var o in players) if (o != null && o != p && o.health > 0) others.Add(o);
        if (others.Count == 0) return;
        BeginPlayerPick(p, others, i =>
        {
            var giver = i >= 0 && i < others.Count ? others[i] : others[0];
            StartCoroutine(Busy(DivorcePapersRoutine(p, giver)));
        }, KindDivorcePlayer);
    }

    private IEnumerator DivorcePapersRoutine(PlayerData receiver, PlayerData giver)
    {
        string src = LogCardName("Divorce Papers");
        int coins = giver.coins / 2;
        int loot = LootInHand(giver).Count / 2;
        LogGame($"{LogName(giver)} le da a {LogName(receiver)} {coins}¢ y {loot} carta(s) de Loot ({src})");
        if (coins > 0)
        {
            TransferCoins(giver, receiver, coins); // dar monedas no es "ganar ¢"
            yield return new WaitForSeconds(0.6f);
        }
        // Las cartas las elige quien las da, de a una
        for (int k = 0; k < loot && LootInHand(giver).Count > 0; k++)
            yield return GiveChosenLootRoutine(receiver, giver, 5);
        // Luego, un objeto no eterno elegido por quien lo da
        var items = GetDonatableItems(giver, null).FindAll(c => !c.hiddenCurse);
        if (items.Count == 0) yield break;
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var c in items) opts.Add(new KeyValuePair<PlayerData, CardData>(giver, c));
        bool done = false;
        BeginItemPick(giver, opts, idx =>
        {
            var item = idx >= 0 && idx < opts.Count ? opts[idx].Value : opts[Random.Range(0, opts.Count)].Value; // dar es obligatorio
            if (giver.activeItems.Contains(item) || giver.passiveItems.Contains(item))
            {
                LogGame($"{LogName(giver)} le da {LogCard(item)} a {LogName(receiver)} ({src})");
                TransferItem(giver, receiver, item);
            }
            done = true;
        }, KindDivorceItem);
        while (!done && _cardDecision != null) yield return null;
    }

    // ---------------------------------------------------------------- Abaddon

    private int _abaddonPending; // muertes de Abaddon a punto de aplicarse (la cadena espera)

    /// <summary>¿'p' tiene Abaddon en juego?</summary>
    private CardData AbaddonOf(PlayerData p)
    {
        if (p == null || p.passiveItems == null) return null;
        foreach (var c in p.passiveItems)
            if (c != null && !c.silenced && c.cardName == "Abaddon") return c;
        return null;
    }

    /// <summary>
    /// Abaddon: "cada vez que recibas daño, ¡mueres!". No entra en la cadena: se aplica al instante, SOLO si el daño llegó a quitar vida
    /// (si Yum Heart, Soul Heart, The Dead Cat, etc. lo previenen por completo, no muere; si previenen solo una parte, muere).
    /// </summary>
    private void CheckAbaddonAfterDamage(PlayerData p)
    {
        if (p == null || p.health <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        var abaddon = AbaddonOf(p);
        if (abaddon == null) return;
        // Primero se ve el golpe (la vida baja y suena el daño); un momento después, Abaddon lo mata
        _abaddonPending++;
        RunAfterDelay(0.8f, () =>
        {
            _abaddonPending = Mathf.Max(0, _abaddonPending - 1);
            if (p.health > 0 && p.passiveItems.Contains(abaddon)) AbaddonKill(p, abaddon);
        });
    }

    /// <summary>Abaddon: cada vez que su dueño recibe daño, muere.</summary>
    internal void AbaddonKill(PlayerData p, CardData abaddon)
    {
        if (p == null || p.health <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        LogGame($"{LogName(p)} recibió daño y muere ({LogCardName(abaddon != null ? abaddon.cardName : "Abaddon")})");
        KillPlayer(p);
    }

    // ---------------------------------------------------------------- Athame

    /// <summary>Athame: 'p' elige un jugador con cartas de Loot; ese jugador descarta 'count' (las elige él).</summary>
    internal void BeginAthame(PlayerData p, int count)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && LootInHand(o).Count > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(p, opts, i =>
        {
            if (i < 0 || i >= opts.Count) return;
            var t = opts[i];
            LogGame($"{LogName(t)} descarta {count} carta(s) de Loot ({LogCardName("Athame")})");
            BeginDiscardLootCount(t, count);
        }, KindAthamePlayer);
    }

    // ---------------------------------------------------------------- 1-Up!

    /// <summary>
    /// 1-Up!: "cuando fueras a morir en tu turno, destruye esto. Si lo haces, previene la muerte, cúrate a tu vida máxima y cancela tu ataque.
    /// Puedes atacar una vez adicional en este turno." (Reemplazo de la muerte, como Broken Ankh.)
    /// </summary>
    internal void OneUpSave(PlayerData p, CardData oneUp)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var ctx = CurrentTrigger;
        bool owned = oneUp != null && (p.activeItems.Contains(oneUp) || p.passiveItems.Contains(oneUp));
        if (!owned) { ctx?.applyGain?.Invoke(ctx.amount); return; } // ya no está: muere normalmente
        DiscardOwnedItem(p, oneUp);
        ctx?.applyGain?.Invoke(0); // se previene la muerte
        int heal = p.maxHealth - p.health;
        if (heal > 0) HealPlayer(p, heal);
        LogGame($"{LogName(p)} evita la muerte y se cura por completo ({LogCardName("1-Up!")})");
        bool attacking = (isInCombat && combatPlayer == p) || (pvpInProgress && GetCurrentPlayer() == p);
        if (attacking) CancelWholeAttack(true); // cancela el ataque y da uno adicional
        else GrantExtraAttack(p, 1);
    }
}
