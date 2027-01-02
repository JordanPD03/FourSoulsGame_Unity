using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tesoros: Godhead (tirada a 1 o 6), Goat Head (descartar y lootear al final del turno), Glass Cannon, Flush!, Finger! y Empty Vessel.
/// </summary>
public partial class GameManager
{
    internal const int KindGoatHead = 35;      // Goat Head: carta de Loot a descartar (panel; prefijo = cuántas lleva descartadas)
    internal const int KindGlassCannon = 36;   // Glass Cannon: objeto a destruir (tablero, obligatorio)
    internal const int KindFingerMine = 37;    // Finger!: objeto propio que das (tablero)
    internal const int KindFingerTheirs = 38;  // Finger!: objeto del otro jugador que recibes (tablero)
    internal const int ChoiceSetGodhead = 13, ChoiceSetFlush = 14, ChoiceSetGoatHead = 15;

    // ---------------------------------------------------------------- Godhead

    /// <summary>Godhead: 'player' cambia la tirada pendiente de la cadena a 1 o a 6.</summary>
    internal void BeginGodheadPick(PlayerData player)
    {
        if (player == null || NetworkPrototypeHelper.IsRemoteClient) return;
        PickRollLink(player, null, l => BeginChoice(player, ChoiceSetGodhead, 0, idx =>
        {
            if (idx < 0 || l.state != ChainLinkState.Pending) return;
            l.rollValue = Mathf.Clamp(idx == 0 ? 1 : 6, 1, Mathf.Max(1, l.sides));
            l.label = $"Tirada: {l.rollValue}";
            OnChainRollChanged?.Invoke(l.id, l.rollValue, false);
            FireRollValueChanged(l); // cambiada a 1: Dad's Lost Coin
        }));
    }

    // ---------------------------------------------------------------- Goat Head

    internal bool HasLootInHand(PlayerData p) => p != null && LootInHand(p).Count > 0;

    /// <summary>
    /// Goat Head: marca directamente en el abanico de su mano las cartas de Loot que descarta (las que quiera) y pulsa "Listo";
    /// se descartan juntas y lootea esa cantidad. Los demás ven "X está descartando".
    /// </summary>
    internal void BeginGoatHead(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || LootInHand(p).Count == 0) return;
        StartCoroutine(Busy(GoatHeadRoutine(p)));
    }

    private bool _lootDiscardFinishRequested;
    /// <summary>Descarte libre en curso (Goat Head): se elige cualquier número de cartas y se termina con "Listo".</summary>
    public bool IsOpenLootDiscard => awaitingLootDiscardSelection && _lootPromptKind == 4;
    public bool IsLocalLootSelector => awaitingLootDiscardSelection && lootSelectionPlayer != null && IsLocalPlayer(lootSelectionPlayer);
    public int LootDiscardPickedCount => _lootDiscardPicked.Count;
    /// <summary>Servidor: avisa a todos que un jugador está (true) / terminó de (false) descartar.</summary>
    public event System.Action<PlayerData, bool> OnPlayerDiscardingNotice;

    /// <summary>Servidor: quien elige pulsó "Listo" ('requester' null = el jugador local del host).</summary>
    internal void FinishOpenLootDiscardSelection(PlayerData requester)
    {
        if (!IsOpenLootDiscard || lootSelectionPlayer == null) return;
        if (requester != null && requester != lootSelectionPlayer) return;
        _lootDiscardFinishRequested = true;
    }

    /// <summary>Aviso persistente de espera ("X está eligiendo...") en la pantalla local.</summary>
    public void ShowWaitNotice(string text) { if (turnAnnouncerUI != null) turnAnnouncerUI.ShowPersistentMessage(text); }
    public void HideWaitNotice() { if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage(); }

    internal bool DiscardNoticeChoosing;
    public bool OtherPlayerChoosingHand { get; private set; } // el aviso es "eligiendo una carta" (Bum Friend / Incubus) en vez de "descartando"

    internal void Network_MirrorDiscardingNotice(PlayerData p, bool on, bool choosing = false)
    {
        if (p == null || IsLocalPlayer(p)) return;
        OtherPlayerChoosingHand = on; // la cadena se oculta mientras otro elige cartas de su mano (se ve el aviso)
        if (turnAnnouncerUI == null) return;
        if (on) turnAnnouncerUI.ShowPersistentMessage(choosing ? $"{p.playerName} está eligiendo una carta de su mano..." : $"{p.playerName} está descartando...");
        else turnAnnouncerUI.HideMessage();
    }

    private System.Collections.IEnumerator GoatHeadRoutine(PlayerData p)
    {
        int max = LootInHand(p).Count;
        var chosenList = new List<CardData>();
        _lootDiscardFinishRequested = false;
        OnPlayerDiscardingNotice?.Invoke(p, true);
        Network_MirrorDiscardingNotice(p, true); // el host, si no es quien descarta
        BeginLootDiscardSelection(p, sel => { if (sel != null && !chosenList.Contains(sel)) chosenList.Add(sel); }, max, 4);
        float elapsed = 0f, timeout = GameClock.NoLimit;
        while (awaitingLootDiscardSelection && !_lootDiscardFinishRequested && elapsed < timeout) { elapsed += GameClock.DeltaTime; yield return null; }
        if (awaitingLootDiscardSelection && !_lootDiscardFinishRequested) OnLootDiscardSelectionTimedOut?.Invoke(p); // limpia la selección del cliente
        _lootDiscardFinishRequested = false;
        awaitingLootDiscardSelection = false; lootSelectionPlayer = null; onLootDiscardSelected = null; pendingLootSelectionCandidate = null;
        _lootDiscardNeeded = 1; _lootDiscardPicked.Clear();
        SetSelectionOverlay(false);
        if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage();
        OnPlayerDiscardingNotice?.Invoke(p, false);
        Network_MirrorDiscardingNotice(p, false); // el host: vuelve a mostrar la cadena

        // Solo las marcadas (descarte voluntario: si se acaba el tiempo no se completa al azar)
        chosenList.RemoveAll(c => c == null || !p.hand.Contains(c));
        foreach (var c in chosenList)
        {
            Vector3? startPos = TryGetPlayerHandWorldPosition(p);
            int handIndex = p.hand.IndexOf(c);
            DiscardCard(p, c);
            OnDeathPenaltyLootDiscarded?.Invoke(p, c, handIndex);
            if (!IsLocalPlayer(p))
            {
                if (startPos.HasValue) AnimateItemToDiscard(c, p, startPos.Value, 0.2f);
                else ResumeDiscardVisuals(c.cardType, refreshNow: true);
            }
            yield return new WaitForSeconds(0.15f);
        }
        if (chosenList.Count == 0) yield break;
        yield return new WaitForSeconds(slideDuration + 0.3f);
        float wait = 0f;
        while (ShouldSuppressDiscardVisuals(CardType.Loot) && wait < 3f) { wait += GameClock.DeltaTime; yield return null; }
        GiveLootCards(p, chosenList.Count);
    }

    // ---------------------------------------------------------------- Glass Cannon

    internal List<KeyValuePair<PlayerData, CardData>> OtherItemOptions(CardData except)
    {
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return opts;
        foreach (var o in players)
        {
            if (o == null) continue;
            foreach (var c in GetDonatableItems(o, except))
                if (!IsCurse(c) && !c.hiddenCurse) opts.Add(new KeyValuePair<PlayerData, CardData>(o, c));
        }
        return opts;
    }

    internal bool HasOtherDestroyableItem(CardData except) => OtherItemOptions(except).Count > 0;

    /// <summary>Glass Cannon: destruye otro objeto (obligatorio), luego tira: 1-5 se destruye y lootea 2; 6 se recarga.</summary>
    internal void BeginGlassCannon(PlayerData owner, CardData cannon)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        var opts = OtherItemOptions(cannon);
        if (opts.Count == 0) return;
        BeginItemPick(owner, opts, idx =>
        {
            if (idx < 0 || idx >= opts.Count) idx = Random.Range(0, opts.Count); // destruir es obligatorio
            var kv = opts[idx];
            if (kv.Key.activeItems.Contains(kv.Value) || kv.Key.passiveItems.Contains(kv.Value)) DiscardOwnedItem(kv.Key, kv.Value);
            RollDice(6, r =>
            {
                if (r >= 6) { if (cannon != null) RechargeItemCard(owner, cannon); }
                else
                {
                    if (cannon != null) DiscardOwnedItem(owner, cannon);
                    GiveLootCards(owner, 2);
                }
            }, owner);
        }, KindGlassCannon);
    }

    // ---------------------------------------------------------------- Flush!

    private bool FlushMonstersAvailable()
    {
        var mgr = MonsterSlotManager.Instance;
        if (mgr == null) return false;
        foreach (var s in mgr.GetAllSlots()) if (s != null && s.HasMonster() && !(isInCombat && s == combatSlot)) return true;
        return false;
    }

    private bool FlushShopAvailable()
    {
        if (shopRevealed == null) return false;
        foreach (var c in shopRevealed) if (c != null) return true;
        return false;
    }

    internal bool CanFlush() => FlushMonstersAvailable() || FlushShopAvailable();

    /// <summary>Flush!: elige uno: monstruos no atacados al fondo de su mazo, o la tienda al fondo del mazo de Tesoros (y se reponen).</summary>
    internal void BeginFlush(PlayerData player)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || player == null) return;
        int mask = (FlushMonstersAvailable() ? 1 : 0) | (FlushShopAvailable() ? 2 : 0);
        if (mask == 0) return;
        BeginChoice(player, ChoiceSetFlush, mask, idx =>
        {
            if (idx == 0 && (mask & 1) != 0) FlushMonsters();
            else if (idx == 1 && (mask & 2) != 0) FlushShop();
        });
    }

    private void FlushMonsters()
    {
        var mgr = MonsterSlotManager.Instance;
        if (mgr == null) return;
        var deck = GetDeck(DeckType.Monster); // Monstruos: la cima es el índice 0, el fondo el final
        foreach (var slot in new List<MonsterSlot>(mgr.GetAllSlots()))
        {
            if (slot == null || slot.IsSpecialSlot || !slot.HasMonster() || (isInCombat && slot == combatSlot)) continue;
            for (int guard = 0; guard < 12 && slot.HasMonster(); guard++)
            {
                var m = slot.GetMonsterData();
                bool overlay = false;
                try { overlay = slot.HasOverlay(); } catch { overlay = false; }
                if (m != null)
                {
                    if (m.sourceScriptableObject != null) { m.health = m.sourceScriptableObject.health; m.roomHealthBonus = 0; } // vuelve al mazo sin daño
                    if (deck != null) deck.Add(m);
                }
                if (overlay) slot.RemoveTopMonsterOnly(); else slot.ClearMonster();
            }
            mgr.DrawMonsterToSlot(slot);
            NotifyMonsterSlotContentChanged(slot);
        }
    }

    private void FlushShop()
    {
        var deck = GetDeck(DeckType.Treasure); // Tesoros: la cima es el final, el fondo el índice 0
        if (deck == null || shopRevealed == null) return;
        for (int s = 0; s < shopRevealed.Count; s++)
        {
            if (shopRevealed[s] == null) continue;
            deck.Insert(0, shopRevealed[s]);
            shopRevealed[s] = null;
        }
        for (int s = 0; s < shopRevealed.Count; s++) shopRevealed[s] = DrawTopTreasure();
        OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));
    }

    // ---------------------------------------------------------------- Finger!

    private List<KeyValuePair<PlayerData, CardData>> SwappableItems(PlayerData p)
    {
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        if (p == null) return opts;
        foreach (var c in GetDonatableItems(p, null))
            if (!IsCurse(c) && !c.hiddenCurse) opts.Add(new KeyValuePair<PlayerData, CardData>(p, c));
        return opts;
    }

    internal bool CanFingerSwap(PlayerData owner, PlayerData other) =>
        owner != null && other != null && owner != other && SwappableItems(owner).Count > 0 && SwappableItems(other).Count > 0;

    /// <summary>Finger!: 'owner' puede intercambiar un objeto suyo no eterno con uno no eterno de 'other' (clic derecho: no intercambiar).</summary>
    internal void BeginFinger(PlayerData owner, PlayerData other)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || !CanFingerSwap(owner, other)) return;
        var mine = SwappableItems(owner);
        BeginItemPick(owner, mine, mi =>
        {
            if (mi < 0 || mi >= mine.Count) return; // no quiso intercambiar
            var give = mine[mi].Value;
            var theirs = SwappableItems(other);
            if (theirs.Count == 0) return;
            BeginItemPick(owner, theirs, ti =>
            {
                if (ti < 0 || ti >= theirs.Count) return;
                var take = theirs[ti].Value;
                if (!owner.activeItems.Contains(give) && !owner.passiveItems.Contains(give)) return;
                if (!other.activeItems.Contains(take) && !other.passiveItems.Contains(take)) return;
                TransferItem(other, owner, take);
                TransferItem(owner, other, give);
            }, KindFingerTheirs);
        }, KindFingerMine);
    }

    // ---------------------------------------------------------------- Empty Vessel

    /// <summary>Empty Vessel: +N a las tiradas de ataque de 'p' mientras tenga 0¢.</summary>
    internal static int BrokeAttackRollBonus(PlayerData p)
    {
        if (p == null) return 0;
        int n = 0;
        foreach (var it in OwnedItems(p))
        {
            n += Mathf.Max(0, it.attackRollBonus);                          // Meat!: siempre
            if (p.coins == 0) n += Mathf.Max(0, it.attackRollBonusIfBroke); // Empty Vessel: con 0¢
        }
        return n;
    }
}
