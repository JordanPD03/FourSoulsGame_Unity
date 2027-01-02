using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tesoros: Decoy (intercambiar con un objeto de otro jugador), Diplopia (copia de un objeto pasivo hasta el final del turno),
/// Dead Bird (con un 3, robar una carta de la mano de quien tiró) y Dad's Lost Coin (con un 1, forzar a re-tirar).
/// </summary>
public partial class GameManager
{
    internal const int KindDecoySwap = 31;     // Decoy: objeto de otro jugador por el que se intercambia (tablero)
    internal const int KindDiplopiaPick = 32;  // Diplopia: objeto pasivo a copiar (tablero)
    internal const int KindDeadBirdHand = 33;  // Dead Bird: carta de la mano de quien tiró un 3 (panel; prefijo = índice del dueño de la mano)
    internal const int KindDadsLostCoin = 34;  // Dad's Lost Coin: ¿forzar a re-tirar el 1?

    /// <summary>Servidor: un objeto pasó a ser copia de otro (src) o volvió a ser él mismo (src == null). El bridge lo replica.</summary>
    public event System.Action<PlayerData, CardData, CardData> OnItemCopyChanged;

    // ---------------------------------------------------------------- Decoy

    private List<KeyValuePair<PlayerData, CardData>> DecoyOptions(PlayerData owner)
    {
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        if (owner == null || players == null) return opts;
        foreach (var o in players)
        {
            if (o == null || o == owner) continue;
            foreach (var c in GetDonatableItems(o, null))
                if (!IsCurse(c) && !c.hiddenCurse) opts.Add(new KeyValuePair<PlayerData, CardData>(o, c));
        }
        return opts;
    }

    internal bool HasDecoyTarget(PlayerData owner) => DecoyOptions(owner).Count > 0;

    /// <summary>Decoy: su dueño elige un objeto no eterno de otro jugador y lo intercambia por el Decoy.</summary>
    internal void BeginDecoy(PlayerData owner, CardData decoy)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        var opts = DecoyOptions(owner);
        if (opts.Count == 0) return;
        BeginItemPick(owner, opts, idx =>
        {
            if (idx < 0 || idx >= opts.Count) return;
            var victim = opts[idx].Key;
            var item = opts[idx].Value;
            if (victim == null || item == null || (!victim.activeItems.Contains(item) && !victim.passiveItems.Contains(item))) return;
            if (decoy != null && !owner.activeItems.Contains(decoy) && !owner.passiveItems.Contains(decoy)) return; // ya no tiene el Decoy: no hay intercambio
            TransferItem(victim, owner, item);
            if (decoy != null) TransferItem(owner, victim, decoy);
        }, KindDecoySwap);
    }

    // ---------------------------------------------------------------- Diplopia

    private readonly List<CardData> _itemCopies = new List<CardData>();

    private List<KeyValuePair<PlayerData, CardData>> DiplopiaOptions(CardData self)
    {
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return opts;
        foreach (var o in players)
        {
            if (o == null) continue;
            foreach (var c in o.passiveItems)
                if (c != null && c != self && !c.isEternal && c.cardType != CardType.Soul && !IsCurse(c) && !c.hiddenCurse && !c.IsTemporaryCopy)
                    opts.Add(new KeyValuePair<PlayerData, CardData>(o, c));
        }
        return opts;
    }

    /// <summary>Objetos pasivos de la tienda que Diplopia puede copiar (índices de slot).</summary>
    private List<int> DiplopiaShopOptions()
    {
        var list = new List<int>();
        if (shopRevealed == null) return list;
        for (int s = 0; s < shopRevealed.Count; s++)
        {
            var c = shopRevealed[s];
            if (c != null && c.isPassive && !c.isEternal && !c.hiddenCurse && !IsCurse(c)) list.Add(s);
        }
        return list;
    }

    internal bool HasDiplopiaTarget(CardData self) => DiplopiaOptions(self).Count > 0 || DiplopiaShopOptions().Count > 0;

    /// <summary>Diplopia: elige un objeto pasivo no eterno (de cualquier jugador); se convierte en una copia suya hasta el final del turno.</summary>
    internal void BeginDiplopia(PlayerData owner, CardData diplopia)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || diplopia == null) return;
        var opts = DiplopiaOptions(diplopia);
        var shopSlots = DiplopiaShopOptions(); // también los objetos pasivos de la tienda
        int total = opts.Count + shopSlots.Count;
        if (total == 0) return;
        var first = opts.Count > 0 ? opts[0].Value : shopRevealed[shopSlots[0]];
        System.Action<int> onPick = idx =>
        {
            if (idx < 0 || idx >= total) return;
            var src = idx < opts.Count ? opts[idx].Value : shopRevealed[shopSlots[idx - opts.Count]];
            if (src == null || (!owner.activeItems.Contains(diplopia) && !owner.passiveItems.Contains(diplopia))) return;
            MakeItemCopy(owner, diplopia, src);
        };
        _cardDecision = new CardDecision { player = owner, card = first, itemOptions = opts, shopSlotOptions = shopSlots, onPick = onPick, kind = KindDiplopiaPick, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, first, true);
        ShowCardDecisionLocal(owner, first, KindDiplopiaPick, null, null, opts, CardDecisionOptionIds);
    }

    private void MakeItemCopy(PlayerData owner, CardData item, CardData src)
    {
        item.BecomeCopyOf(src);
        item.isReady = true; // como objeto pasivo no se ve girado
        if (owner.activeItems.Remove(item)) owner.passiveItems.Add(item);
        if (!_itemCopies.Contains(item)) _itemCopies.Add(item);
        OnPassiveItemTriggered?.Invoke(owner, src);
        OnItemCopyChanged?.Invoke(owner, item, src);
        RefreshBoardItems(owner);
        OnItemsChanged?.Invoke(owner);
    }

    /// <summary>Final del turno: las copias temporales (Diplopia) vuelven a ser ellas mismas (giradas: ya se usaron).</summary>
    private void RevertItemCopies()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || _itemCopies.Count == 0) return;
        foreach (var item in new List<CardData>(_itemCopies))
        {
            if (item == null || !item.IsTemporaryCopy) continue;
            PlayerData owner = null;
            foreach (var p in players) if (p != null && (p.passiveItems.Contains(item) || p.activeItems.Contains(item))) { owner = p; break; }
            ApplyRevertCopy(owner, item);
            if (owner != null) OnItemCopyChanged?.Invoke(owner, item, null);
        }
        _itemCopies.Clear();
    }

    private void ApplyRevertCopy(PlayerData owner, CardData item)
    {
        item.RevertCopy();
        item.isReady = false;
        if (owner == null) return;
        if (!item.isPassive && owner.passiveItems.Remove(item)) owner.activeItems.Add(item);
        RefreshBoardItems(owner);
        OnItemsChanged?.Invoke(owner);
    }

    /// <summary>Clientes: reflejan la copia (srcCardId >= 0) o su fin (-1).</summary>
    internal void Network_MirrorItemCopy(PlayerData owner, int itemCardId, CardData src, int copyMode = 0)
    {
        if (owner == null) return;
        CardData item = owner.passiveItems.Find(c => c != null && c.cardId == itemCardId) ?? owner.activeItems.Find(c => c != null && c.cardId == itemCardId);
        if (item == null) return;
        if (copyMode == 3 || (src == null && item.IsGlitchCopy)) { Network_MirrorGlitchCopy(owner, item, src); return; } // Glitch
        if (src != null && copyMode == 1) { ApplyClayCopy(owner, item, src); return; } // Modeling Clay
        if (src != null)
        {
            item.BecomeCopyOf(src);
            item.isReady = true;
            if (owner.activeItems.Remove(item)) owner.passiveItems.Add(item);
            RefreshBoardItems(owner);
            OnItemsChanged?.Invoke(owner);
        }
        else if (item.IsTemporaryCopy) ApplyRevertCopy(owner, item);
    }

    // ---------------------------------------------------------------- Dead Bird

    /// <summary>Dead Bird: 'owner' mira la mano de 'victim' y puede robarle una carta de Loot.</summary>
    internal void BeginDeadBird(PlayerData owner, PlayerData victim, int srcFlag = 0)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || victim == null || victim == owner || victim.hand == null || victim.hand.Count == 0) return;
        var cards = new List<CardData>(victim.hand);
        int vi = players.IndexOf(victim) + srcFlag; // srcFlag 100: Joker (solo cambia el título)
        _cardDecision = new CardDecision
        {
            player = owner, card = cards[0], options = cards, kind = KindDeadBirdHand, swapTheirCount = vi,
            deadline = GameClock.Now + CardDecisionTimeoutSeconds,
            onPick = idx =>
            {
                if (idx < 0 || idx >= cards.Count) return;
                var c = cards[idx];
                if (!victim.hand.Contains(c)) return;
                StartCoroutine(Busy(StealRandomLootRoutine(owner, victim, c)));
            }
        };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, cards[0], true);
        ShowCardDecisionLocal(owner, cards[0], KindDeadBirdHand, cards, null, null, new[] { vi });
    }

    // ---------------------------------------------------------------- Dad's Lost Coin

    /// <summary>Dad's Lost Coin: su dueño decide si la tirada de 1 que está debajo se vuelve a tirar.</summary>
    internal static int LostCoinValue(CardData c) => c != null && c.cardName == "The Missing Page" ? 5 : 1;

    internal void BeginDadsLostCoin(PlayerData owner, CardData coin)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || coin == null) return;
        int v = LostCoinValue(coin); // Dad's Lost Coin: 1; The Missing Page: 5
        PickRollLink(owner, x => x.rollValue == v, rl => BeginCardDecision(owner, coin, yes => { if (yes) RerollRollLink(rl); }, KindDadsLostCoin));
    }
}
