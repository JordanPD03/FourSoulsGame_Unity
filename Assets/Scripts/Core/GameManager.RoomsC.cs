using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Habitaciones (lote 3): Challenge Room, Eden's Blessing, Dice Room! / !!! / !!!! / !!!!! / !!!!!!, Devil Beggar (solo assets)
/// y Conjoined Twin. Toda la lógica corre en el servidor (u offline).
/// </summary>
public partial class GameManager
{
    internal const int KindEdensBlessing = 69;  // Eden's Blessing: objeto propio a re-rolear (opcional)
    internal const int KindConjoinedKill = 70;  // Conjoined Twin: otro jugador al que mata quien mató al monstruo

    // ---------------------------------------------------------------- Muerte de un monstruo: Challenge Room / Conjoined Twin

    private void FireRoomMonsterDied(PlayerData killer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || currentRoom == null) return;
        var room = currentRoom;
        var active = GetCurrentPlayer();
        if (room.roomPassive == RoomPassive.ChallengeRoom && active != null)
        {
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = room, label = $"{room.cardName}: tira (4-6: ataca una vez más)" };
            link.resolve = () =>
            {
                RollDice(6, v =>
                {
                    if (v >= 4 && active == GetCurrentPlayer()) GrantExtraAttack(active, 1, false, true); // la vena: debe atacar
                }, active);
                return true;
            };
            PushChainLink(link);
        }
        else if (room.roomPassive == RoomPassive.ConjoinedTwin && killer != null)
        {
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = killer, card = room, label = $"{room.cardName}: {killer.playerName} mata a otro jugador" };
            link.resolve = () => { BeginConjoinedKill(killer); return true; };
            PushChainLink(link);
        }
    }

    /// <summary>Conjoined Twin: 'killer' elige otro jugador vivo y lo mata (obligatorio: sin elegir a tiempo, al azar).</summary>
    private void BeginConjoinedKill(PlayerData killer)
    {
        if (killer == null || players == null) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o != killer && o.health > 0) opts.Add(o);
        if (opts.Count == 0) return;
        if (opts.Count == 1) { KillPlayer(opts[0]); return; }
        BeginPlayerPick(killer, opts, i => KillPlayer(opts[i >= 0 && i < opts.Count ? i : Random.Range(0, opts.Count)]), KindConjoinedKill);
    }

    // ---------------------------------------------------------------- Floor Spikes / Equality

    /// <summary>Floor Spikes: cada vez que un jugador tire un 1, este recibe 1 de daño (entra en la cadena).</summary>
    private void FireRoomRollTriggers(PlayerData roller, int value)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || currentRoom == null || roller == null) return;
        if (value == 6) AddSocialGoal(4); // Social Goals: tira un 6 tres veces
        var room = currentRoom;
        if (room.roomPassive != RoomPassive.FloorSpikes || value != 1 || roller.health <= 0) return;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = roller, card = room, label = $"{room.cardName}: {roller.playerName} recibe 1 de daño" };
        link.resolve = () => { if (roller.health > 0) ChangePlayerHealth(roller, -1); return true; };
        PushChainLink(link);
    }

    private int _equalityDepth;
    private int _suppressCoinGainAnim; // Equality: las animaciones de monedas se lanzan aparte, una por jugador

    /// <summary>Equality: si un jugador fuera a ganar ¢, en su lugar cada jugador (en orden de turno) gana esa cantidad.</summary>
    private bool TryEqualityGain(PlayerData player, int amount)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || _equalityDepth > 0 || _noCoinReplacement > 0 || amount <= 0 || currentRoom == null || currentRoom.roomPassive != RoomPassive.Equality) return false;
        // La animación de origen (p.ej. desde el descarte de Loot, esperando a que llegue la carta) era UNA sola: cada jugador
        // pisaba al anterior y solo se veía la última. Aquí se anima a cada jugador que gana, uno tras otro.
        Vector2? start = pendingCoinAnimStartScreenPos;
        bool waitDiscard = pendingCoinWaitForDiscard;
        pendingCoinWaitForDiscard = false; pendingCoinPlayer = null; pendingCoinAmount = 0;
        pendingCoinAnimStartScreenPos = null; pendingCoinShouldDelay = false;
        var gainers = new List<PlayerData>();
        _equalityDepth++;
        _suppressCoinGainAnim++;
        try { foreach (var p in PlayersInTurnOrder()) if (p != null) { ChangePlayerCoins(p, amount); gainers.Add(p); } }
        finally { _equalityDepth--; _suppressCoinGainAnim--; }
        float delay = waitDiscard ? 0.7f : 0.08f;
        foreach (var p in gainers) { StartCoroutine(PlayCoinAnimDelayed(p, amount, start, delay)); delay += 0.15f; }
        return true;
    }

    // ---------------------------------------------------------------- Eden's Blessing

    /// <summary>Inicio del turno: el jugador activo puede re-rolear un objeto que controle (clic derecho: no).</summary>
    internal void BeginEdensBlessing(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null) return;
        var items = RerollableItemsOf(p);
        if (items.Count == 0) return;
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var it in items) opts.Add(new KeyValuePair<PlayerData, CardData>(p, it));
        BeginItemPick(p, opts, i =>
        {
            if (i < 0 || i >= opts.Count) return; // no quiso re-rolear
            StartCoroutine(Busy(RerollListRoutine(p, new List<CardData> { opts[i].Value })));
        }, KindEdensBlessing);
    }

    // ---------------------------------------------------------------- Dice Rooms

    /// <summary>Re-rolea objetos en grupos de hasta 5: los tesoros nuevos de un grupo se revelan juntos y el siguiente grupo espera a que lleguen al tablero.</summary>
    private IEnumerator RerollListRoutine(PlayerData p, List<CardData> items)
    {
        int inBatch = 0;
        foreach (var it in items)
        {
            if (p == null || (!p.activeItems.Contains(it) && !p.passiveItems.Contains(it))) continue;
            RerollItem(p, it);
            if (++inBatch < MaxRevealsAtOnce) { yield return new WaitForSeconds(0.08f); continue; }
            inBatch = 0;
            yield return WaitRevealsDone();
        }
        if (inBatch > 0) yield return WaitRevealsDone();
    }

    private IEnumerator WaitRevealsDone()
    {
        yield return new WaitForSeconds(0.3f);
        float w = 0f;
        while (TreasureRevealActive && w < 15f) { w += GameClock.DeltaTime; yield return null; }
        yield return new WaitForSeconds(0.6f);
    }

    /// <summary>Re-rolea cada objeto de 'only' (o de cada jugador en orden de turno si es null).</summary>
    private IEnumerator RerollEveryItemRoutine(PlayerData only)
    {
        var targets = new List<PlayerData>();
        if (only != null) targets.Add(only);
        else foreach (var p in PlayersInTurnOrder()) if (p != null) targets.Add(p);
        foreach (var p in targets) yield return StartCoroutine(RerollListRoutine(p, RerollableItemsOf(p))); // la lista se toma antes: los tesoros nuevos no se vuelven a re-rolear
    }

    internal void BeginRerollEveryItem(PlayerData only) { if (!NetworkPrototypeHelper.IsRemoteClient) StartCoroutine(Busy(RerollEveryItemRoutine(only))); }

    /// <summary>Pon cada monstruo (de cada espacio, también los de abajo) en el descarte; los espacios se reponen del mazo.</summary>
    internal void DiscardEveryMonsterInPlay()
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        var mgr = MonsterSlotManager.Instance;
        if (mgr == null) return;
        foreach (var slot in new List<MonsterSlot>(mgr.GetAllSlots()))
        {
            if (slot == null || slot.IsSpecialSlot || (isInCombat && slot == combatSlot)) continue; // Gus no sale de su espacio
            for (int guard = 0; guard < 12 && slot.HasMonster(); guard++)
            {
                var m = slot.GetMonsterData();
                if (m == null || IsMonsterDying(m)) break; // muriendo: su efecto aún no se resolvió
                ReplaceMonsterInSlot(mgr, slot);
            }
        }
    }

    /// <summary>Pon cada objeto de la tienda en el descarte (cada espacio se repone con la cima del mazo de Tesoros).</summary>
    internal void DiscardWholeShop()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || shopRevealed == null) return;
        for (int s = 0; s < shopRevealed.Count; s++) if (shopRevealed[s] != null) DiscardShopSlot(s);
    }

    /// <summary>Dice Room!!!!!!: re-rolea cada objeto en juego, cada jugador descarta su mano y lootea 3, y cada monstruo va al descarte.</summary>
    internal void BeginDiceRoomSix() { if (!NetworkPrototypeHelper.IsRemoteClient) StartCoroutine(Busy(DiceRoomSixRoutine())); }

    private IEnumerator DiceRoomSixRoutine()
    {
        yield return StartCoroutine(RerollEveryItemRoutine(null));
        DiscardHandAndLootAll(3, null);
        yield return new WaitForSeconds(2.5f);
        DiscardEveryMonsterInPlay();
        yield return new WaitForSeconds(1.0f);
    }
}
