using System.Collections.Generic;
using UnityEngine;

/// <summary>Herramientas del menú de depuración (F1). Solo se usan en el servidor/host: los cambios llegan a los clientes por los eventos normales.</summary>
public partial class GameManager
{
    /// <summary>Si es > 0, la próxima tirada de dado sale con este valor (y se vuelve a 0).</summary>
    internal int DebugNextRoll;

    internal List<CardData> DebugDeck(DeckType d) => GetDeck(d);

    /// <summary>Índice de la cima de un mazo (Tesoros: el final de la lista; los demás: el índice 0).</summary>
    internal static int DebugTopIndex(DeckType d, List<CardData> deck) => d == DeckType.Treasure ? deck.Count - 1 : 0;

    internal void DebugMoveToTop(DeckType d, CardData c)
    {
        var deck = GetDeck(d);
        if (deck == null || c == null || !deck.Remove(c)) return;
        if (d == DeckType.Treasure) deck.Add(c); else deck.Insert(0, c);
    }

    internal void DebugMoveToBottom(DeckType d, CardData c)
    {
        var deck = GetDeck(d);
        if (deck == null || c == null || !deck.Remove(c)) return;
        if (d == DeckType.Treasure) deck.Insert(0, c); else deck.Add(c);
    }

    internal void DebugShuffle(DeckType d) { var deck = GetDeck(d); if (deck != null) ShuffleDeck(deck); }

    /// <summary>Da esta carta concreta del mazo a 'p' (Tesoros: con su animación; Loot: a la mano).</summary>
    internal void DebugGiveFromDeck(DeckType d, CardData c, PlayerData p)
    {
        if (p == null || c == null) return;
        DebugMoveToTop(d, c);
        if (d == DeckType.Treasure) GrantTreasureToPlayer(p);
        else if (d == DeckType.Loot) GiveLootCards(p, 1);
    }

    internal void DebugDiscardLoot(PlayerData p, int n)
    {
        if (p == null) return;
        for (int k = 0; k < n; k++)
        {
            var l = LootInHand(p);
            if (l.Count == 0) return;
            var c = l[Random.Range(0, l.Count)];
            Vector3? startPos = TryGetPlayerHandWorldPosition(p);
            int handIndex = p.hand.IndexOf(c);
            DiscardCard(p, c);
            OnDeathPenaltyLootDiscarded?.Invoke(p, c, handIndex);
            if (!IsLocalPlayer(p))
            {
                if (startPos.HasValue) AnimateItemToDiscard(c, p, startPos.Value, 0.2f);
                else ResumeDiscardVisuals(c.cardType, refreshNow: true);
            }
        }
    }

    internal void DebugChangeAttack(PlayerData p, int delta)
    {
        if (p == null || delta == 0) return;
        p.attackDamage = Mathf.Max(0, p.attackDamage + delta);
        OnPlayerAttackChanged?.Invoke(p, p.attackDamage);
    }

    internal void DebugRechargeAll(PlayerData p)
    {
        if (p == null) return;
        foreach (var it in new List<CardData>(p.activeItems)) if (it != null && !it.isReady && it.cardType != CardType.Soul) RechargeItemCard(p, it);
    }

    internal void DebugSetState(PlayerData p, System.Action<PlayerData> change)
    {
        if (p == null || change == null) return;
        change(p);
        OnPlayerLootStateChanged?.Invoke(p);
    }

    /// <summary>+1 alma: una copia de Lost Soul (la carta de Loot que se vuelve alma); si no existe, un alma sin carta.</summary>
    internal void DebugGiveSoul(PlayerData p)
    {
        if (p == null) return;
        CardData soul = null;
        foreach (var so in BuildCardRegistry().Values)
            if (so != null && so.effects != null && so.effects.Exists(e => e is LootBecomesSoulEffect)) { soul = so.ToCardData(); break; }
        if (soul != null) soul.cardType = CardType.Soul;
        AddSouls(p, 1, soul);
        if (p.souls >= soulsToWin) DeclareWinner(p);
    }

    internal void DebugKill(PlayerData p) { if (p != null && p.health > 0) KillPlayer(p); }
}
