using System;
using DG.Tweening;
using UnityEngine.UI;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Objetos eternos de Lilith (Incubus), Eve (The Curse) y Blue Baby (Forever Alone). Solo servidor/offline:
/// las elecciones usan el sistema de decisiones de carta (BeginChoice / BeginPlayerPick / BeginCardPick).
/// </summary>
public partial class GameManager
{
    /// <summary>Una carta salió de una mano sin pasar por el descarte (Incubus): los clientes la sacan de la mano espejada.</summary>
    public event Action<PlayerData, CardData, int> OnHandCardRemoved;
    /// <summary>Una carta entró a una mano sin robarse del mazo (Incubus): el dueño la recibe, los demás ven solo el conteo.</summary>
    public event Action<PlayerData, CardData> OnHandCardGained;
    /// <summary>Una carta cambió de pila: (modo 0 = mazo → descarte, 1 = descarte → mazo; tipo de carta; id de carta).</summary>
    public event Action<int, int, int> OnPileMoved;

    // ---------------------------------------------------------------- Utilidades de mano / pilas

    private void RefreshHandLocal(PlayerData p)
    {
        if (p == null) return;
        OnHandCountChanged?.Invoke(p);
        if (ShowsHandOf(p)) RebuildHandUIForPlayer(p);
    }

    private void RemoveFromHand(PlayerData p, CardData c)
    {
        int i = p.hand.IndexOf(c);
        if (i < 0) return;
        p.hand.RemoveAt(i);
        OnHandCardRemoved?.Invoke(p, c, i);
        RefreshHandLocal(p);
    }

    private void AddToHand(PlayerData p, CardData c)
    {
        p.hand.Add(c);
        OnHandCardGained?.Invoke(p, c);
        RefreshHandLocal(p);
    }

    private static List<CardData> LootInHand(PlayerData p)
    {
        var list = new List<CardData>();
        if (p == null) return list;
        foreach (var c in p.hand) if (c != null && c.cardType == CardType.Loot) list.Add(c);
        return list;
    }

    private static DeckType DeckFromIndex(int i)
    {
        switch (i) { case 1: return DeckType.Treasure; case 2: return DeckType.Monster; case 3: return DeckType.Room; default: return DeckType.Loot; }
    }

    private static CardType DiscardTypeFromIndex(int i)
    {
        switch (i) { case 1: return CardType.Treasure; case 2: return CardType.Monster; case 3: return CardType.Room; default: return CardType.Loot; }
    }

    /// <summary>Mensaje superior de una selección directa en el tablero (se oculta con HideSelectionPrompt).</summary>
    internal void ShowSelectionPrompt(string msg) { if (turnAnnouncerUI != null && !string.IsNullOrEmpty(msg)) turnAnnouncerUI.ShowPersistentMessage(msg); }
    internal void HideSelectionPrompt() { if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage(); }

    private static bool DiscardHasCards(int idx)
    {
        var pile = Instance != null ? Instance.GetDiscardPile(DiscardTypeFromIndex(idx)) : null;
        return pile != null && pile.Count > 0;
    }

    private void RefreshDiscardPileTop(CardType type)
    {
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetDiscardPile(type, out var pile) && pile != null) { pile.RefreshTop(); return; }
        foreach (var p in FindObjectsByType<DiscardPileUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (p != null && p.isDiscardPile && p.pileType == type) p.RefreshTop();
    }

    private Vector2? TryGetDeckScreenPosition(DeckType deck)
    {
        foreach (var wt in FindObjectsByType<WorldTargetable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (wt == null || wt.targetType != TargetType.Deck || wt.deckType != deck) continue;
            var r = wt.GetComponentInChildren<Renderer>();
            return WorldToScreenPoint(r != null ? r.bounds.center : wt.transform.position);
        }
        return null;
    }

    private static DeckType DeckOfCardType(CardType t)
    {
        switch (t) { case CardType.Treasure: return DeckType.Treasure; case CardType.Monster: return DeckType.Monster; case CardType.Room: return DeckType.Room; default: return DeckType.Loot; }
    }

    /// <summary>Solo visual: la carta vuela de un mazo a su descarte (mode 0) o del descarte a su mazo (mode 1).</summary>
    internal System.Collections.IEnumerator PileFlightRoutine(int mode, CardData card, CardType? pileType = null)
    {
        if (mode == 1) AudioManager.Play(GameAudioHooks.SfxToDeck, 0.9f, 0.05f, 0.08f); // vuelve al mazo
        RectTransform layer = animationLayer;
        if (layer == null && playerHandUI != null)
        {
            var canvas = playerHandUI.GetComponentInParent<Canvas>();
            if (canvas != null) layer = canvas.transform as RectTransform;
        }
        var type = pileType ?? card.cardType; // los eventos/maldiciones del mazo de Monstruos van a SU descarte (Potato Peeler)
        var deckPos = TryGetDeckScreenPosition(DeckOfCardType(type));
        var discPos = TryGetDiscardPileScreenCenter(type);
        var s = mode == 0 ? deckPos : discPos;
        var e = mode == 0 ? discPos : deckPos;
        if (mode >= PileModeShopSlot) { s = ShopSlotScreenPos(mode - PileModeShopSlot); e = discPos; } // Restock: de la tienda al descarte
        Sprite sprite = card.frontSprite != null ? card.frontSprite : (!string.IsNullOrEmpty(card.frontSpritePath) ? Resources.Load<Sprite>(card.frontSpritePath) : null);
        if (sprite == null) sprite = cardBackSprite;
        if (layer == null || !s.HasValue || !e.HasValue || sprite == null) yield break;
        Vector2 size = animCardSize;
        var prefabRect = cardPrefab != null ? cardPrefab.GetComponent<RectTransform>() : null;
        if (usePrefabSizeForAnim && prefabRect != null && prefabRect.sizeDelta != Vector2.zero) size = prefabRect.sizeDelta * prefabSizeAnimScale;
        // Carta horizontal (habitaciones): mismo alto de lado a lado, respetando la proporción del dibujo (antes salía angosta)
        float aspect = sprite.rect.height > 0f ? sprite.rect.width / sprite.rect.height : 0f;
        if (aspect > 1f) size = new Vector2(size.x * aspect, size.x);
        var temp = new GameObject("PileFlightAnim", typeof(RectTransform), typeof(Image));
        var rt = temp.GetComponent<RectTransform>();
        rt.SetParent(layer, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        var img = temp.GetComponent<Image>();
        img.sprite = sprite; img.raycastTarget = false;
        var cv = layer.GetComponentInParent<Canvas>();
        Camera cam = cv != null && cv.renderMode != RenderMode.ScreenSpaceOverlay ? cv.worldCamera : null;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, s.Value, cam, out var p0)
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, e.Value, cam, out var p1))
        {
            rt.anchoredPosition = p0;
            yield return rt.DOAnchorPos(p1, slideDuration).SetEase(Ease.InOutQuad).SetLink(temp).WaitForCompletion();
        }
        Destroy(temp);
    }

    private System.Collections.IEnumerator PileMoveVisualRoutine(int mode, CardData card, CardType? pileType = null)
    {
        var type = pileType ?? card.cardType;
        if (mode == 1) RefreshDiscardPileTop(type); // la carta ya salió del descarte: se ve la siguiente mientras vuela
        yield return StartCoroutine(PileFlightRoutine(mode, card, type));
        RefreshDiscardPileTop(type);
    }

    /// <summary>Los clientes copian el movimiento de pila (el servidor ya lo hizo).</summary>
    internal void Network_MirrorPileMoved(int mode, int cardTypeInt, CardData card)
    {
        if (card == null) return;
        var type = (CardType)cardTypeInt;
        var pile = GetDiscardPile(type);
        if (mode == 0 || mode >= PileModeShopSlot) // al descarte (desde el mazo, o desde un espacio de la tienda: Restock)
        {
            if (!pile.Contains(card)) pile.Add(card);
        }
        else
        {
            int i = pile.FindLastIndex(c => c != null && c.cardId == card.cardId);
            if (i >= 0) pile.RemoveAt(i);
            if (mode == 1 && type == CardType.Monster) ResetMonsterToPrinted(card); // del descarte a la cima del mazo: vuelve sano
        }
        if (mode == 2) { QueueLootFlightFromDiscard(card); RefreshDiscardPileTop(type); return; } // Compost: el vuelo lo hace el looteo
        StartCoroutine(PileMoveVisualRoutine(mode, card, type));
    }

    // ---------------------------------------------------------------- Incubus

    /// <summary>Se dispara en el servidor al inicio de un vuelo de carta (dorso) de una mano a otra; los clientes lo reproducen.</summary>
    public event Action<int, int> OnHandToHandFlight;

    /// <summary>Solo visual: una carta boca abajo vuela de la mano de 'from' a la de 'to' (mismo tamaño que las cartas de reparto).</summary>
    /// <summary>Hasta cuándo se oculta la cadena por una carta que vuela entre manos / a la cima del mazo.</summary>
    public float HandFlightHidesChainUntil { get; private set; }

    internal void PlayHandToHandFlight(int fromIdx, int toIdx)
    {
        var a = GetPlayer(fromIdx); var b = toIdx >= 0 ? GetPlayer(toIdx) : null;
        if (a == null || (b == null && toIdx != -1)) return; // toIdx -1 = a la cima del mazo de Loot (Bum Friend, Incubus)
        HandFlightHidesChainUntil = Time.unscaledTime + HandFlightWait + 0.2f; // la cadena no tapa (ni queda debajo de) la carta que vuela
        StartCoroutine(HandToHandFlightRoutine(a, b));
    }

    private System.Collections.IEnumerator HandToHandFlightRoutine(PlayerData from, PlayerData to)
    {
        RectTransform layer = animationLayer;
        if (layer == null && playerHandUI != null)
        {
            var canvas = playerHandUI.GetComponentInParent<Canvas>();
            if (canvas != null) layer = canvas.transform as RectTransform;
        }
        var s = TryGetPlayerHandScreenPosition(from);
        var e = to != null ? TryGetPlayerHandScreenPosition(to) : TryGetLootDeckScreenPosition();
        if (layer == null || !s.HasValue || !e.HasValue || cardBackSprite == null) yield break;
        Vector2 size = animCardSize;
        var prefabRect = cardPrefab != null ? cardPrefab.GetComponent<RectTransform>() : null;
        if (usePrefabSizeForAnim && prefabRect != null && prefabRect.sizeDelta != Vector2.zero) size = prefabRect.sizeDelta * prefabSizeAnimScale;
        var temp = new GameObject("HandToHandAnim", typeof(RectTransform), typeof(Image));
        var rt = temp.GetComponent<RectTransform>();
        rt.SetParent(layer, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        var img = temp.GetComponent<Image>();
        img.sprite = cardBackSprite; img.raycastTarget = false;
        var cv = layer.GetComponentInParent<Canvas>();
        Camera cam = cv != null && cv.renderMode != RenderMode.ScreenSpaceOverlay ? cv.worldCamera : null;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, s.Value, cam, out var p0)
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, e.Value, cam, out var p1))
        {
            rt.anchoredPosition = p0;
            rt.DOLocalRotate(new Vector3(0f, 0f, UnityEngine.Random.Range(-25f, 25f)), slideDuration).SetLink(temp);
            yield return rt.DOJumpAnchorPos(p1, 60f, 1, slideDuration).SetEase(Ease.InOutQuad).SetLink(temp).WaitForCompletion();
        }
        Destroy(temp);
    }

    // Efectos de personaje con pasos animados/interactivos en curso: la cadena espera a que terminen del todo antes de resolver el siguiente eslabón
    private int _charEffectBusy;
    internal bool CharEffectBusy => _charEffectBusy > 0;
    private System.Collections.IEnumerator Busy(System.Collections.IEnumerator inner)
    {
        _charEffectBusy++;
        try { while (inner.MoveNext()) yield return inner.Current; }
        finally { _charEffectBusy = Mathf.Max(0, _charEffectBusy - 1); }
    }

    private const float HandFlightWait = 0.8f; // un poco más que slideDuration

    /// <summary>Incubus (1): mira la mano de un jugador; en un panel doble eliges una carta de cada mano para intercambiarlas.</summary>
    internal void BeginIncubusSwap(PlayerData player)
    {
        if (player == null) return;
        var others = new List<PlayerData>();
        foreach (var p in players) if (p != null && p != player && p.health > 0 && LootInHand(p).Count > 0) others.Add(p);
        if (others.Count == 0) return;
        BeginPlayerPick(player, others, ti =>
        {
            if (ti < 0) return;
            var target = others[ti];
            var theirs = LootInHand(target);
            var mine = LootInHand(player);
            if (theirs.Count == 0) return;
            if (mine.Count == 0) { BeginCardDecision(player, theirs[0], _ => { }, 12); return; } // sin cartas propias: solo mira (con la 1ª carta)
            BeginSwapPick(player, theirs, mine, code =>
            {
                if (code < 0) return;
                int theirIdx = code / 100, myIdx = code % 100;
                if (theirIdx >= theirs.Count || myIdx >= mine.Count) return;
                StartCoroutine(Busy(IncubusSwapRoutine(player, target, mine[myIdx], theirs[theirIdx])));
            });
        }, 6);
    }

    private System.Collections.IEnumerator IncubusSwapRoutine(PlayerData player, PlayerData target, CardData myCard, CardData theirCard)
    {
        if (!player.hand.Contains(myCard) || !target.hand.Contains(theirCard)) yield break;
        // 1) quien activó el efecto da su carta
        RemoveFromHand(player, myCard);
        OnHandToHandFlight?.Invoke(player.playerId, target.playerId);
        PlayHandToHandFlight(player.playerId, target.playerId);
        yield return new WaitForSeconds(HandFlightWait);
        AddToHand(target, myCard);
        // 2) luego el jugador afectado da la suya
        if (target.hand.Contains(theirCard))
        {
            RemoveFromHand(target, theirCard);
            OnHandToHandFlight?.Invoke(target.playerId, player.playerId);
            PlayHandToHandFlight(target.playerId, player.playerId);
            yield return new WaitForSeconds(HandFlightWait);
        }
        AddToHand(player, theirCard);
    }

    /// <summary>Elige UNA carta de Loot de la mano directamente en el abanico (como el descarte por muerte). null si se agota el tiempo.</summary>
    private System.Collections.IEnumerator PickHandCardRoutine(PlayerData player, int promptKind, Action<CardData> done)
    {
        CardData chosen = null; bool got = false;
        // Los demás ven "X está eligiendo una carta de su mano..." mientras elige (antes solo se veía la cadena)
        DiscardNoticeChoosing = true;
        OnPlayerDiscardingNotice?.Invoke(player, true);
        Network_MirrorDiscardingNotice(player, true, true); // el host, si no es quien elige
        BeginLootDiscardSelection(player, c => { chosen = c; got = true; }, 1, promptKind);
        float elapsed = 0f;
        while (!got && awaitingLootDiscardSelection && elapsed < GameClock.NoLimit) { elapsed += GameClock.DeltaTime; yield return null; }
        if (!got)
        {
            OnLootDiscardSelectionTimedOut?.Invoke(player);
            awaitingLootDiscardSelection = false; lootSelectionPlayer = null; onLootDiscardSelected = null; pendingLootSelectionCandidate = null;
            _lootDiscardNeeded = 1; _lootDiscardPicked.Clear();
            SetSelectionOverlay(false);
            if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage();
        }
        OnPlayerDiscardingNotice?.Invoke(player, false);
        DiscardNoticeChoosing = false;
        Network_MirrorDiscardingNotice(player, false); // el host: quita el aviso y vuelve a mostrar la cadena
        done?.Invoke(chosen);
    }

    /// <summary>Incubus (2): lootea 1, luego pon una carta de tu mano (elegida en el abanico) sobre la cima del mazo de Loot.</summary>
    internal void BeginLootThenTopDeck(PlayerData player)
    {
        if (player == null) return;
        GiveLootCards(player, 1);
        StartCoroutine(Busy(LootThenTopDeckRoutine(player)));
    }

    private System.Collections.IEnumerator LootThenTopDeckRoutine(PlayerData player)
    {
        yield return new WaitForSeconds(0.9f); // que llegue la carta recién looteada al abanico
        var mine = LootInHand(player);
        if (mine.Count == 0) yield break;
        CardData pick = null;
        yield return PickHandCardRoutine(player, 1, c => pick = c);
        if (pick == null || !player.hand.Contains(pick)) pick = mine[mine.Count - 1]; // obligatorio: sin respuesta, la última
        RemoveFromHand(player, pick);
        OnHandToHandFlight?.Invoke(player.playerId, -1); // la carta vuela boca abajo de la mano a la cima del mazo de Loot
        PlayHandToHandFlight(player.playerId, -1);
        yield return new WaitForSeconds(HandFlightWait);
        lootDeck.Insert(0, pick);
    }

    // ---------------------------------------------------------------- Forever Alone

    /// <summary>Forever Alone (1): roba monedas de otro jugador.</summary>
    internal void BeginStealCoins(PlayerData player, int amount)
    {
        if (player == null || amount <= 0) return;
        var others = new List<PlayerData>();
        foreach (var p in players) if (p != null && p != player && p.health > 0 && p.coins > 0) others.Add(p);
        if (others.Count == 0) return;
        System.Action<int> steal = ti =>
        {
            if (ti < 0) return;
            var t = others[ti];
            int n = Mathf.Min(amount, t.coins);
            if (n <= 0) return;
            TransferCoins(t, player, n); // las monedas vuelan de las monedas de la víctima a las del que roba
        };
        if (others.Count == 1) { steal(0); return; } // un solo jugador posible: no hay nada que elegir (ni aviso de espera)
        BeginPlayerPick(player, others, steal, 7);
    }

    /// <summary>Servidor: avisa a los clientes que la próxima ganancia de monedas de 'to' sale de las monedas de 'from'.</summary>
    public event System.Action<PlayerData, PlayerData> OnCoinTransfer;
    private readonly Dictionary<int, int> _coinGainFrom = new Dictionary<int, int>(); // cliente: jugador que gana → jugador de cuyas monedas salen

    /// <summary>Mueve 'n' monedas de 'from' a 'to': la animación sale del contador de monedas de 'from' y llega al de 'to'.</summary>
    internal void TransferCoins(PlayerData from, PlayerData to, int n)
    {
        if (from == null || to == null || n <= 0) return;
        OnCoinTransfer?.Invoke(from, to); // antes que los cambios de monedas (los RPC llegan en orden)
        ChangePlayerCoins(from, -n);
        pendingCoinAnimStartScreenPos = PlayerCoinsScreenPos(from);
        // Robar / recibir monedas de otro jugador NO es "ganar ¢": sin Equality, Poker Chip, Counterfeit Penny, Magnet...
        _suppressCoinTriggers++; _giftingCoins++;
        try { ChangePlayerCoins(to, n); }
        finally { _suppressCoinTriggers = Mathf.Max(0, _suppressCoinTriggers - 1); _giftingCoins = Mathf.Max(0, _giftingCoins - 1); }
    }

    private Vector2? PlayerCoinsScreenPos(PlayerData p)
    {
        if (p == null || UIRegistry.Instance == null || !UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var board) || board == null) return null;
        var t = board.GetCoinsWorldTransform();
        return t != null ? WorldToScreenPoint(t.position) : (Vector2?)null;
    }

    internal void Network_MirrorCoinTransfer(PlayerData from, PlayerData to)
    {
        if (from != null && to != null) _coinGainFrom[to.playerId] = from.playerId;
    }

    /// <summary>Forever Alone (2): mira la carta de la cima de un mazo.</summary>
    internal void BeginPeekChosenDeck(PlayerData player)
    {
        if (player == null) return;
        BeginChoice(player, ChoiceSetDeck, 1, idx =>
        {
            if (idx < 0) return;
            var top = PeekTopCard(DeckFromIndex(idx));
            if (top == null) return;
            BeginCardDecision(player, top, _ => { }, 12);
        });
    }

    /// <summary>Forever Alone (3): descarta una carta de Loot (elegida en el abanico), luego lootea 1.</summary>
    internal void BeginDiscardThenLoot(PlayerData player)
    {
        if (player == null) return;
        if (LootInHand(player).Count == 0) { GiveLootCards(player, 1); return; }
        StartCoroutine(Busy(DiscardThenLootRoutine(player)));
    }

    private System.Collections.IEnumerator DiscardThenLootRoutine(PlayerData player)
    {
        CardData c = null;
        yield return PickHandCardRoutine(player, 2, x => c = x);
        if (c == null || !player.hand.Contains(c)) { var l = LootInHand(player); c = l.Count > 0 ? l[0] : null; } // obligatorio: sin respuesta, la primera
        if (c != null && player.hand.Contains(c))
        {
            Vector3? startPos = TryGetPlayerHandWorldPosition(player);
            int handIndex = player.hand.IndexOf(c);
            DiscardCard(player, c);
            OnDeathPenaltyLootDiscarded?.Invoke(player, c, handIndex);
            if (!IsLocalPlayer(player))
            {
                if (startPos.HasValue) AnimateItemToDiscard(c, player, startPos.Value, 0.2f);
                else ResumeDiscardVisuals(c.cardType, refreshNow: true);
            }
            // Que termine el vuelo de descarte (y se actualice la pila) ANTES de lootear: si no, ambas animaciones se pisan
            yield return new WaitForSeconds(slideDuration + 0.3f);
            float wait = 0f;
            while (ShouldSuppressDiscardVisuals(CardType.Loot) && wait < 3f) { wait += GameClock.DeltaTime; yield return null; }
        }
        GiveLootCards(player, 1);
    }

    /// <summary>¿Hay algún objeto activo gastado (de cualquier jugador) que se pueda recargar? (Lil Battery / Mega Battery solo se juegan si sí.)</summary>
    internal bool HasRechargeableItem()
    {
        if (players == null) return false;
        foreach (var p in players)
        {
            if (p == null || p.health <= 0 || IsRoundOneDead(p)) continue; // los objetos de un jugador muerto no se recargan
            foreach (var item in p.activeItems)
                if (item != null && !item.isPassive && !item.isReady && item.cardType != CardType.Soul && !item.rechargeOnlyBySelf) return true;
        }
        return false;
    }

    /// <summary>"Cada vez que recibas daño, recarga esto."</summary>
    internal void RechargeItemCard(PlayerData player, CardData item)
    {
        if (player == null || item == null || item.isReady) return;
        if (!RechargeAllowed(item)) return; // Spindown Dice: solo su propio efecto lo recarga
        item.isReady = true;
        OnItemRecharged?.Invoke(player, item);
        OnItemStateChanged?.Invoke(player, item);
        RefreshBoardItems(player);
        OnItemsChanged?.Invoke(player);
    }

    // ---------------------------------------------------------------- The Curse

    /// <summary>The Curse (pasivo): pon la carta de la cima de un mazo (que eliges) al descarte.</summary>
    internal void BeginDeckTopToDiscard(PlayerData player)
    {
        if (player == null) return;
        BeginChoice(player, ChoiceSetDeck, 0, idx =>
        {
            if (idx < 0) return;
            var deck = DeckFromIndex(idx);
            var list = GetDeck(deck);
            if (list == null || list.Count == 0) return;
            int ti = deck == DeckType.Treasure ? list.Count - 1 : 0;
            var top = list[ti];
            list.RemoveAt(ti);
            GetDiscardPile(top.cardType).Add(top);
            OnPileMoved?.Invoke(0, (int)top.cardType, top.cardId);
            StartCoroutine(Busy(PileMoveVisualRoutine(0, top)));
        });
    }

    /// <summary>The Curse (activo): pon la carta de la cima de un descarte sobre la cima de su mazo.</summary>
    internal void BeginDiscardTopToDeck(PlayerData player)
    {
        if (player == null) return;
        if (!DiscardHasCards(0) && !DiscardHasCards(1) && !DiscardHasCards(2) && !DiscardHasCards(3)) return; // todos los descartes vacíos: nada que hacer
        BeginChoice(player, ChoiceSetDiscard, 0, idx =>
        {
            if (idx < 0) return;
            var type = DiscardTypeFromIndex(idx);
            var pile = GetDiscardPile(type);
            if (pile == null || pile.Count == 0) return;
            var top = pile[pile.Count - 1];
            pile.RemoveAt(pile.Count - 1);
            var deck = GetDeck(idx == 1 ? DeckType.Treasure : idx == 2 ? DeckType.Monster : idx == 3 ? DeckType.Room : DeckType.Loot);
            if (idx == 1) deck.Add(top); else deck.Insert(0, top); // Tesoro: la cima es el final; las demás, el índice 0
            OnPileMoved?.Invoke(1, (int)type, top.cardId);
            StartCoroutine(Busy(PileMoveVisualRoutine(1, top)));
        });
    }

    // ---------------------------------------------------------------- Eden

    private bool _decksPrepared;      // el servidor ya creó los mazos antes del setup (para la elección de Eden)
    private CardData _edenItem;       // objeto inicial elegido por Eden (se vuelve eterno)

    internal int EdenPlayerIndex()
    {
        for (int i = 0; i < players.Count; i++) if (players[i] != null && players[i].character == CharacterType.Eden) return i;
        return -1;
    }

    /// <summary>Servidor: crea los mazos ya (si hace falta) y devuelve las 3 cartas de la cima del mazo de Tesoros (sin sacarlas).</summary>
    internal List<CardData> EdenPrepareOptions()
    {
        if (EdenPlayerIndex() < 0) return null;
        if (!networkDecksApplied && !_decksPrepared) { CreateTestCards(); _decksPrepared = true; }
        // Se toman las 3 primeras cartas válidas desde la cima. Las que no sirven (se destruyen solas) quedan justo debajo
        // de las opciones, así las opciones siguen siendo exactamente la cima (EdenApplyChoice retira la cima).
        var options = new List<CardData>();
        var skipped = new List<CardData>();
        int scanned = 0;
        for (int i = treasureDeck.Count - 1; i >= 0 && options.Count < 3; i--)
        {
            var c = treasureDeck[i];
            scanned++;
            if (CanBeEdenStartingItem(c)) options.Add(c); else skipped.Add(c);
        }
        if (skipped.Count > 0)
        {
            treasureDeck.RemoveRange(treasureDeck.Count - scanned, scanned);
            for (int i = skipped.Count - 1; i >= 0; i--) treasureDeck.Add(skipped[i]);
            for (int i = options.Count - 1; i >= 0; i--) treasureDeck.Add(options[i]); // options[0] queda en la cima
        }
        return options;
    }

    /// <summary>¿Puede ser el objeto eterno inicial de Eden? No los que se destruyen/descartan solos (un eterno no puede
    /// destruirse): The Dead Cat (se descarta al quedarse sin contadores) y los de un solo uso.</summary>
    private static bool CanBeEdenStartingItem(CardData c)
    {
        if (c == null) return false;
        if (c.isSingleUse) return false;
        if (c.preventsDamageWithCounters) return false;
        if (c.cardName == "The Chest") return false; // se vuelve un alma al destruirse: no tiene sentido como eterno
        if (c.hiddenCurse || IsCurse(c)) return false; // Baby Haunt / Daddy Haunt: son maldiciones (se pasan a otro jugador)
        // Se destruyen solos al usarlos (Box!, Pandora's Box, Chaos Card, Glass Cannon, Mom's Shovel, The D4): un eterno no puede destruirse
        if (!string.IsNullOrEmpty(c.description) && c.description.ToLowerInvariant().Contains("destruye esto")) return false;
        return true;
    }

    /// <summary>Servidor: aplica la elección. La carta pasa a Eden como eterna; las otras van al fondo del mazo en orden aleatorio. Devuelve el cardId elegido.</summary>
    internal int EdenApplyChoice(List<CardData> options, int chosenIndex)
    {
        if (options == null || options.Count == 0) return -1;
        if (chosenIndex < 0 || chosenIndex >= options.Count) chosenIndex = UnityEngine.Random.Range(0, options.Count); // sin respuesta a tiempo: al azar
        for (int i = 0; i < options.Count; i++) if (treasureDeck.Count > 0) treasureDeck.RemoveAt(treasureDeck.Count - 1);
        var chosen = options[chosenIndex];
        var rest = new List<CardData>(options);
        rest.RemoveAt(chosenIndex);
        for (int i = rest.Count - 1; i > 0; i--) { int j = UnityEngine.Random.Range(0, i + 1); (rest[i], rest[j]) = (rest[j], rest[i]); }
        foreach (var c in rest) treasureDeck.Insert(0, c); // fondo del mazo (la cima es el final de la lista)
        _edenItem = chosen;
        return chosen.cardId;
    }

    /// <summary>Cliente: recibe el objeto elegido por Eden (el servidor ya ordenó el mazo en consecuencia).</summary>
    internal void SetEdenItem(int cardId, Dictionary<int, CardDataSO> registry)
    {
        _edenItem = null;
        if (cardId >= 0 && registry != null && registry.TryGetValue(cardId, out var so) && so != null) _edenItem = so.ToCardData();
    }

    /// <summary>Concede a Eden su objeto elegido como eterno (se llama desde GrantCharacterEternals).</summary>
    private void GrantEdenItem(PlayerData p)
    {
        if (p == null || p.character != CharacterType.Eden || _edenItem == null) return;
        if (p.activeItems.Contains(_edenItem) || p.passiveItems.Contains(_edenItem)) return;
        _edenItem.isEternal = true;
        _edenItem.triggerSpent = false;
        if (_edenItem.isPassive) p.passiveItems.Add(_edenItem); else p.activeItems.Add(_edenItem);
        OnCardPlayed?.Invoke(p, _edenItem);
    }

    /// <summary>Respaldo sin red (hotseat): Eden elige tras el setup. En red la elección ocurre durante la selección de personaje.</summary>
    private System.Collections.IEnumerator EdenPickThenStartRoutine(PlayerData eden)
    {
        var options = EdenPrepareOptions();
        if (options != null && options.Count > 0)
        {
            int chosenIndex = -2;
            BeginCardPick(eden, options, idx => chosenIndex = idx, 13);
            while (chosenIndex == -2) yield return null;
            EdenApplyChoice(options, chosenIndex);
            GrantEdenItem(eden);
            RefreshBoardItems(eden);
        }
        yield return null;
        ApplyRoundOneDeath();
        StartPlayerTurn(0);
    }
}
