using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote N: Daddy Long Legs, Cursed Eye, Black Candle, Euthanasia, Forget Me Now y Distant Admiration.</summary>
public partial class GameManager
{
    internal const int ChoiceSetDaddyLongLegs = 29; // Daddy Long Legs: monstruo o jugador (igual que Bomb Bum)
    internal const int KindForgetSoul = 81;         // Forget Me Now: alma propia a destruir (panel, obligatorio)
    internal const int KindAdmirationPlayer = 82;   // Distant Admiration: otro jugador (tablero)

    private static bool HasItemNamed(PlayerData p, string name)
    {
        if (p == null) return false;
        if (p.passiveItems != null) foreach (var c in p.passiveItems) if (c != null && !c.silenced && c.cardName == name) return true;
        if (p.activeItems != null) foreach (var c in p.activeItems) if (c != null && !c.silenced && c.cardName == name) return true;
        return false;
    }

    // ---------------------------------------------------------------- Cursed Eye

    internal bool IsAttackingMonster(PlayerData p) => p != null && isInCombat && combatPlayer == p && combatSlot != null && combatSlot.HasMonster();

    /// <summary>Cursed Eye (en la cadena, contra un monstruo): +3 de daño solo para esta tirada; se quita al aplicar el golpe.</summary>
    internal void CursedEyeBuff(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (AddAttackForCurrentRoll(3, p)) LogGame($"{LogName(p)} saca un 6: +3 de daño en este golpe ({LogCardName("Cursed Eye")})");
    }

    /// <summary>Cursed Eye en un ataque a un JUGADOR: el +3 se suma directo (ahí la tirada se aplica antes de que salgan los disparadores).</summary>
    internal int CursedEyeBonus(PlayerData attacker, int rollValue)
    {
        if (rollValue != 6 || !HasItemNamed(attacker, "Cursed Eye")) return 0;
        LogGame($"{LogName(attacker)} saca un 6: +3 de daño ({LogCardName("Cursed Eye")})");
        return 3;
    }

    // ---------------------------------------------------------------- Euthanasia

    private readonly Dictionary<int, int> _lastAttackRollThisTurn = new Dictionary<int, int>();
    private int _lastAttackRollSerial = -1;

    /// <summary>Euthanasia: si su dueño saca el mismo resultado en dos tiradas de ataque seguidas en el mismo turno, muere el monstruo que ataca.</summary>
    private void CheckEuthanasia(PlayerData roller, int value)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || roller == null) return;
        if (_lastAttackRollSerial != _turnSerial) { _lastAttackRollThisTurn.Clear(); _lastAttackRollSerial = _turnSerial; }
        bool same = _lastAttackRollThisTurn.TryGetValue(roller.playerId, out var prev) && prev == value;
        _lastAttackRollThisTurn[roller.playerId] = value;
        if (!same || !HasItemNamed(roller, "Euthanasia")) return;
        if (!IsAttackingMonster(roller)) return;
        var target = combatSlot.GetMonsterData();
        if (target == null || IsMonsterDying(target)) return;
        CardData item = null;
        foreach (var c in roller.passiveItems) if (c != null && !c.silenced && c.cardName == "Euthanasia") { item = c; break; }
        if (item == null) foreach (var c in roller.activeItems) if (c != null && !c.silenced && c.cardName == "Euthanasia") { item = c; break; }
        // Entra en la cadena (se puede responder) antes del golpe; al resolver mata al monstruo si sigue siendo el atacado
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = roller, card = item, label = "Euthanasia: muere el monstruo atacado" };
        link.resolve = () =>
        {
            if (!IsAttackingMonster(roller) || combatSlot.GetMonsterData() != target || IsMonsterDying(target)) return true;
            LogGame($"{LogName(roller)} sacó {value} dos veces seguidas: muere {LogCard(target)} ({LogCardName("Euthanasia")})");
            target.health = 0;
            combatSlot.UpdateHealthDisplay();
            MonsterSlotManager.Instance.DefeatMonster(combatSlot, roller); // matar no es daño: no se previene
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Black Candle

    internal const int KindBlackCandleCurse = 83; // Black Candle: maldición revelada a repartir (panel)

    /// <summary>
    /// Black Candle: 1) se muestran las 6 cartas de la cima del mazo de monstruos (solo mirar si hay maldiciones);
    /// 2) cada maldición: se elige en un panel y luego, en el tablero, el jugador que la recibe;
    /// 3) las que no son maldición se ordenan para ir al fondo del mazo.
    /// </summary>
    internal void BeginBlackCandle(PlayerData owner, CardData source)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        StartCoroutine(Busy(BlackCandleRoutine(owner, source)));
    }

    private IEnumerator BlackCandleRoutine(PlayerData owner, CardData source)
    {
        var deck = GetDeck(DeckType.Monster);
        int n = Mathf.Min(6, deck.Count);
        if (n == 0) yield break;
        var revealed = deck.GetRange(0, n);
        var curses = revealed.FindAll(c => c != null && c.monsterKind == MonsterKind.Curse);
        LogGame($"{LogName(owner)} revela {n} cartas del mazo de monstruos: {curses.Count} maldición(es) ({LogCardName("Black Candle")})");
        if (curses.Count == 0)
        {
            // Sin maldiciones: el mismo panel sirve para ordenarlas al fondo
            yield return BlackCandleOrderBottom(owner, source, n);
            yield break;
        }
        // 1) Solo mirar
        BeginSpecialDeckPeek(owner, source, DeckType.Monster, n, 2);
        while (_deckRearrange != null) yield return null;
        // 2) Repartir las maldiciones
        while (curses.Count > 0)
        {
            CardData curse = curses[0];
            if (curses.Count > 1)
            {
                int picked = -1; bool got = false;
                var opts = new List<CardData>(curses);
                BeginCardPick(owner, opts, idx => { picked = idx; got = true; }, KindBlackCandleCurse);
                while (!got && _cardDecision != null) yield return null;
                curse = picked >= 0 && picked < opts.Count ? opts[picked] : opts[0];
            }
            curses.Remove(curse);
            if (!GetDeck(DeckType.Monster).Remove(curse)) continue; // ya no está en el mazo
            var players2 = new List<PlayerData>();
            foreach (var p in players) if (p != null && p.health > 0) players2.Add(p);
            if (players2.Count == 0) players2.Add(owner);
            PlayerData target = null; bool chose = false;
            BeginPlayerPick(owner, players2, i => { target = i >= 0 && i < players2.Count ? players2[i] : owner; chose = true; }, 15);
            while (!chose && _cardDecision != null) yield return null;
            if (target == null) target = owner;
            LogGame($"{LogName(owner)} le da {LogCard(curse)} a {LogName(target)} ({LogCardName("Black Candle")})");
            GiveCurse(target, curse);
            yield return new WaitForSeconds(0.6f);
        }
        // 3) El resto (siguen arriba del mazo, en su orden) se ordena para ir al fondo
        int rest = 0;
        var d = GetDeck(DeckType.Monster);
        foreach (var c in revealed) if (c != null && c.monsterKind != MonsterKind.Curse && rest < d.Count && d[rest] == c) rest++;
        yield return BlackCandleOrderBottom(owner, source, rest);
    }

    private IEnumerator BlackCandleOrderBottom(PlayerData owner, CardData source, int count)
    {
        if (count <= 0) yield break;
        var d = GetDeck(DeckType.Monster);
        if (count == 1) { var c = d[0]; d.RemoveAt(0); d.Add(c); yield break; }
        BeginSpecialDeckPeek(owner, source, DeckType.Monster, count, 4);
        while (_deckRearrange != null) yield return null;
    }

    /// <summary>Black Candle (mode 4): las cartas mostradas van al fondo del mazo de monstruos en el orden elegido (la 1 queda más arriba).</summary>
    private void ApplyBlackCandleBottom(DeckRearrangeSession s, int[] order)
    {
        var peeked = s.peeked;
        var deck = GetDeck(DeckType.Monster);
        if (peeked == null || peeked.Count == 0 || deck.Count < peeked.Count) return;
        for (int i = 0; i < peeked.Count; i++) if (deck[i] != peeked[i]) { Debug.LogWarning("[Black Candle] La cima del mazo cambió: no se mueve nada"); return; }
        var ordered = new List<CardData>();
        bool valid = order != null && order.Length == peeked.Count;
        if (valid)
        {
            var seen = new HashSet<int>();
            foreach (var idx in order) { if (idx < 0 || idx >= peeked.Count || !seen.Add(idx)) { valid = false; break; } ordered.Add(peeked[idx]); }
        }
        if (!valid) { ordered.Clear(); ordered.AddRange(peeked); }
        deck.RemoveRange(0, peeked.Count);
        deck.AddRange(ordered);
        Debug.Log($"[Black Candle] {ordered.Count} cartas al fondo del mazo de monstruos");
    }

    // ---------------------------------------------------------------- Forget Me Now

    /// <summary>Destruye Forget Me Now; si lo hace, cada jugador (también quien lo usó) destruye una alma que controle, elegida por él.</summary>
    internal void BeginForgetMeNow(PlayerData p, CardData item)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (item != null && (p.activeItems.Contains(item) || p.passiveItems.Contains(item))) DiscardOwnedItem(p, item);
        else if (item != null) { Debug.Log("[Forget Me Now] Ya no está en juego: no se destruyó, no hay efecto"); return; }
        StartCoroutine(Busy(ForgetMeNowRoutine()));
    }

    private IEnumerator ForgetMeNowRoutine()
    {
        foreach (var pl in PlayersInTurnOrder())
        {
            if (pl == null || pl.soulCards == null || pl.soulCards.Count == 0) continue;
            var souls = new List<CardData>(pl.soulCards);
            var owner = pl;
            if (souls.Count == 1)
            {
                LogGame($"{LogName(owner)} destruye {LogCard(souls[0])} ({LogCardName("Forget Me Now")})");
                DestroySoul(owner, souls[0]);
                yield return new WaitForSeconds(0.5f);
                continue;
            }
            bool done = false;
            BeginCardPick(owner, souls, idx =>
            {
                var s = idx >= 0 && idx < souls.Count ? souls[idx] : souls[0]; // obligatorio
                if (owner.soulCards.Contains(s))
                {
                    LogGame($"{LogName(owner)} destruye {LogCard(s)} ({LogCardName("Forget Me Now")})");
                    DestroySoul(owner, s);
                }
                done = true;
            }, KindForgetSoul);
            while (!done && _cardDecision != null) yield return null;
            yield return new WaitForSeconds(0.5f);
        }
    }

    // ---------------------------------------------------------------- Distant Admiration

    internal bool HasOtherPlayerWithLoot(PlayerData p)
    {
        if (players == null) return false;
        foreach (var o in players) if (o != null && o != p && o.health > 0 && LootInHand(o).Count > 0) return true;
        return false;
    }

    // Carta que su dueño puede (y debe) jugar gratis por Distant Admiration (las que piden objetivo se juegan a mano)
    private CardData _admirationFreeCard;
    private int _admirationFreeSerial = -1;
    private bool _freeLootDeclare;

    internal bool IsAdmirationFreeCard(PlayerData p, CardData card) =>
        card != null && card == _admirationFreeCard && _admirationFreeSerial == _turnSerial && p != null && p.hand.Contains(card);

    /// <summary>Distant Admiration: elige a otro jugador; te da una carta de Loot (la elige él), se revela y la juegas si puedes, sin gastar tu jugada de Loot.</summary>
    internal void BeginDistantAdmiration(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o != p && o.health > 0 && LootInHand(o).Count > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(p, opts, i =>
        {
            var giver = i >= 0 && i < opts.Count ? opts[i] : opts[0];
            StartCoroutine(Busy(DistantAdmirationRoutine(p, giver)));
        }, KindAdmirationPlayer);
    }

    private IEnumerator DistantAdmirationRoutine(PlayerData receiver, PlayerData giver)
    {
        var loot = LootInHand(giver);
        if (loot.Count == 0) yield break;
        CardData c = null;
        if (loot.Count == 1) c = loot[0];
        else yield return PickHandCardRoutine(giver, 6, x => c = x);
        if (c == null || !giver.hand.Contains(c)) { loot = LootInHand(giver); if (loot.Count == 0) yield break; c = loot[Random.Range(0, loot.Count)]; }
        yield return StealRandomLootRoutine(receiver, giver, c);
        if (!receiver.hand.Contains(c)) yield break;
        LogGame($"{LogName(giver)} le da {LogCard(c)} a {LogName(receiver)}: debe jugarla ({LogCardName("Distant Admiration")})");
        yield return new WaitForSeconds(0.4f);
        ForcePlayLootFree(receiver, c);
        // Si pidió objetivo, la cadena espera a que lo elija (o cancele)
        yield return null;
        while (receiver.hand.Contains(c) && ((TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting)
               || (NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.HasPendingSelection)))
            yield return null;
    }

    /// <summary>Juega 'card' de la mano de 'p' sin gastar su jugada de Loot. Si pide objetivo, queda marcada para que la juegue gratis él mismo.</summary>
    private void ForcePlayLootFree(PlayerData p, CardData card)
    {
        if (p == null || card == null || !p.hand.Contains(card)) return;
        var so = card.sourceScriptableObject;
        if (so != null && so.effects != null)
            foreach (var e in so.effects)
                if (e != null && !e.CanPlayNow(this, p)) { LogGame($"{LogName(p)} no puede jugar {LogCard(card)}: se queda en su mano"); return; }
        if (CardEffectsRequireTarget(card, out _))
        {
            // Necesita elegir objetivo en su pantalla: queda como jugada gratis (sin gastar su jugada) cuando termine la cadena
            _admirationFreeCard = card;
            _admirationFreeSerial = _turnSerial;
            LogGame($"{LogName(p)} juega {LogCard(card)}: elige su objetivo (no gasta su jugada de Loot)");
            if (IsLocalPlayer(p)) RequestPlayCard(p, card); // el host (o sin red): selección local
            else if (NetworkGameBridge.Instance == null || !NetworkGameBridge.Instance.Server_BeginForcedTargetPlay(p, card))
                Debug.LogWarning($"[Distant Admiration] No se pudo pedir el objetivo a {p.playerName}: puede jugarla gratis después");
            return;
        }
        RemoveFromHand(p, card);
        _freeLootDeclare = true;
        try { DeclareLootPlay(p, card, null); }
        finally { _freeLootDeclare = false; }
        if (Chain.IsResolving) Chain.RequestWindowReopen(); // entra encima de lo que se resuelve: se puede responder antes de que resuelva
    }
}
