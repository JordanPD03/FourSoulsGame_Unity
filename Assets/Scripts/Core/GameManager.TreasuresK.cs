using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote K: The D4, The D20, The D10, The Midas Touch (y The Map / The Compass, que reusan el ordenar mazo).</summary>
public partial class GameManager
{
    internal const int KindD4Player = 51;   // The D4: jugador que re-rolea todos sus objetos
    internal const int KindD20Item = 52;    // The D20: objeto que se re-rolea
    internal const int ChoiceSetD10 = 20;   // The D10: espacio de monstruo (no atacado) donde va la cima del mazo

    // ---------------------------------------------------------------- Re-rolear

    /// <summary>Re-rolea 'item' de 'p': se destruye (al descarte, o se vuelve alma si es The Chest) y 'p' gana la cima del mazo de Tesoros.</summary>
    internal void RerollItem(PlayerData p, CardData item)
    {
        if (p == null || item == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (!p.activeItems.Contains(item) && !p.passiveItems.Contains(item)) return;
        if (item.isEternal) return; // los eternos no se pueden destruir
        DiscardOwnedItem(p, item); // (The Chest se vuelve alma ahí mismo)
        GrantTreasureToPlayer(p);
    }

    /// <summary>Objetos que 'p' puede re-rolear: los que controla y no son eternos (ni almas ni maldiciones ocultas).</summary>
    private List<CardData> RerollableItemsOf(PlayerData p)
    {
        var list = new List<CardData>();
        if (p == null) return list;
        foreach (var c in p.activeItems) if (c != null && !c.isEternal && c.cardType != CardType.Soul && c.cardType != CardType.Character) list.Add(c);
        foreach (var c in p.passiveItems) if (c != null && !c.isEternal && c.cardType != CardType.Soul && c.cardType != CardType.Character) list.Add(c);
        return list;
    }

    // ---------------------------------------------------------------- The D4

    /// <summary>The D4: destruye esto; si lo haces, elige un jugador: re-rolea cada objeto que controle.</summary>
    internal void BeginD4(PlayerData owner, CardData d4)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (d4 == null || (!owner.activeItems.Contains(d4) && !owner.passiveItems.Contains(d4))) return; // ya no está: no se puede destruir
        DiscardOwnedItem(owner, d4);
        if (owner.activeItems.Contains(d4) || owner.passiveItems.Contains(d4)) return; // no se destruyó
        var opts = new List<PlayerData>();
        foreach (var p in players) if (p != null && p.health > 0) opts.Add(p);
        if (opts.Count == 0) return;
        BeginPlayerPick(owner, opts, i =>
        {
            if (i < 0 || i >= opts.Count) return;
            StartCoroutine(Busy(RerollAllRoutine(opts[i])));
        }, KindD4Player);
    }

    private IEnumerator RerollAllRoutine(PlayerData p)
    {
        var items = RerollableItemsOf(p);
        foreach (var it in items)
        {
            RerollItem(p, it);
            // Una a la vez: esperar a que la carta nueva termine de revelarse y de volar al tablero antes de la siguiente
            yield return new WaitForSeconds(0.3f);
            float w = 0f;
            while (TreasureRevealActive && w < 8f) { w += Time.unscaledDeltaTime; yield return null; }
            yield return new WaitForSeconds(1.0f);
        }
    }

    // ---------------------------------------------------------------- The D20

    /// <summary>Espacios de la tienda con un objeto que se puede re-rolear (no eterno).</summary>
    private List<int> D20ShopOptions()
    {
        var list = new List<int>();
        if (shopRevealed == null) return list;
        for (int s = 0; s < shopRevealed.Count; s++)
        {
            var c = shopRevealed[s];
            if (c != null && !c.isEternal && !c.hiddenCurse) list.Add(s);
        }
        return list;
    }

    internal bool HasD20Target() => AllDestroyableItems().Count > 0 || D20ShopOptions().Count > 0;

    /// <summary>The D20: re-rolea un objeto, de cualquier jugador o de la tienda (el de la tienda va al descarte y su espacio se repone con la cima del mazo).</summary>
    internal void BeginD20(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = AllDestroyableItems();
        var shopSlots = D20ShopOptions();
        int total = opts.Count + shopSlots.Count;
        if (total == 0) return;
        var first = opts.Count > 0 ? opts[0].Value : shopRevealed[shopSlots[0]];
        System.Action<int> onPick = i =>
        {
            if (i < 0 || i >= total) return;
            if (i < opts.Count) { RerollItem(opts[i].Key, opts[i].Value); return; }
            int s = shopSlots[i - opts.Count];
            if (shopRevealed != null && s < shopRevealed.Count && shopRevealed[s] != null) DiscardShopSlot(s);
        };
        _cardDecision = new CardDecision { player = owner, card = first, itemOptions = opts, shopSlotOptions = shopSlots, onPick = onPick, kind = KindD20Item, deadline = Time.unscaledTime + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, first, true);
        ShowCardDecisionLocal(owner, first, KindD20Item, null, null, opts, CardDecisionOptionIds);
    }

    // ---------------------------------------------------------------- The D10

    private List<int> D10Slots()
    {
        var list = new List<int>();
        var mgr = MonsterSlotManager.Instance;
        var all = mgr != null ? mgr.GetAllSlots() : null;
        if (all == null) return list;
        for (int i = 0; i < all.Count && i < 30; i++)
        {
            if (all[i] == null || all[i].IsRoomSlot) continue; // Gus: no se le pone nada encima
            if (isInCombat && all[i] == combatSlot) continue; // "que no esté siendo atacado"
            list.Add(i);
        }
        return list;
    }

    internal bool HasD10Target() => D10Slots().Count > 0 && GetDeck(DeckType.Monster).Count > 0;

    /// <summary>The D10: puedes poner la cima del mazo de monstruos en un espacio que no esté siendo atacado (clic derecho: no).</summary>
    internal void BeginD10(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient || !HasD10Target()) return;
        int mask = 0;
        foreach (var v in D10Slots()) mask |= 1 << v;
        BeginChoice(owner, ChoiceSetD10, mask, si =>
        {
            if (si < 0 || !D10Slots().Contains(si)) return;
            var mgr = MonsterSlotManager.Instance;
            var all = mgr != null ? mgr.GetAllSlots() : null;
            if (all == null || si >= all.Count || all[si] == null) return;
            var slot = all[si];
            var card = DrawRawMonster();
            if (card == null) return;
            mgr.PlaceOverlayMonster(slot, card); // encima del monstruo que haya (como al atacar el mazo)
            if (card.monsterKind != MonsterKind.Normal) ResolvePlacedSpecial(slot, card, GetCurrentPlayer() ?? owner, true, false); // evento/maldición: hace su efecto
        });
    }

    // ---------------------------------------------------------------- The Midas Touch

    /// <summary>Murió un monstruo: los efectos "cada vez que un monstruo muera" (The Midas Touch) de todos los jugadores entran en la cadena.</summary>
    private void FireMonsterDiedTriggers()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null) return;
        foreach (var p in PlayersInTurnOrder())
            if (p != null) FireTrigger(TriggerEvent.OnMonsterDied, p);
    }
}
