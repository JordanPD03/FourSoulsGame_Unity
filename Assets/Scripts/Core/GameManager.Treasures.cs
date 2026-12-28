using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tesoros: Box!, Blank Card, Belly Button, Baby Haunt, Bob's Brain (elegir un monstruo en el tablero).
/// </summary>
public partial class GameManager
{
    /// <summary>Kind 4: elegir un monstruo en el tablero. 'extra' = máscara de los espacios de monstruo elegibles.</summary>
    internal const int ChoiceSetMonster = 9;

    internal bool IsRoundOneDead(PlayerData p) => p != null && _roundOneDead.Contains(p.playerId);

    // ---------------------------------------------------------------- Belly Button / Baby Haunt

    private static IEnumerable<CardData> OwnedItems(PlayerData p)
    {
        if (p == null) yield break;
        if (p.activeItems != null) foreach (var c in p.activeItems) if (c != null) yield return c;
        if (p.passiveItems != null) foreach (var c in p.passiveItems) if (c != null) yield return c;
    }

    /// <summary>Belly Button: jugadas de Loot adicionales en el turno de 'p'.</summary>
    internal int ExtraLootPlays(PlayerData p)
    {
        int n = 0;
        foreach (var c in OwnedItems(p)) n += Mathf.Max(0, c.extraLootPlays);
        return n;
    }

    /// <summary>Belly Button conseguido (o perdido) a mitad del turno de su dueño: la jugada extra se suma (o se quita) en el acto.</summary>
    private void ReconcileExtraLootPlays()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null || players.Count == 0) return;
        var p = GetCurrentPlayer();
        if (p == null) return;
        int now = ExtraLootPlays(p);
        if (now == p.extraLootPlaysGranted) return;
        p.lootPlaysRemaining = Mathf.Max(0, p.lootPlaysRemaining + now - p.extraLootPlaysGranted);
        p.extraLootPlaysGranted = now;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    /// <summary>Baby Haunt: +N al dado de los monstruos durante el turno de quien lo tenga (también lo usa la UI de los clientes).</summary>
    /// <summary>Tesoros que se están revelando / volando al tablero de su dueño (aún no "llegaron").</summary>
    private static readonly HashSet<CardData> s_itemsArriving = new HashSet<CardData>();

    public int MonsterDiceBonus()
    {
        var cur = GetCurrentPlayer();
        int n = 0;
        foreach (var c in OwnedItems(cur)) if (!s_itemsArriving.Contains(c)) n += Mathf.Max(0, c.monsterDiceOnOwnerTurn); // Soy Milk: cuenta cuando termina de llegar al tablero
        n += RoomMonsterDiceBonus; // White Champions
        return n;
    }

    // ---------------------------------------------------------------- Box! / Blank Card

    /// <summary>Box!: se destruye; si lo hace, su dueño puede jugar cualquier cantidad de cartas de Loot hasta el final del turno.</summary>
    internal void ActivateBox(PlayerData p, CardData box)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (box != null)
        {
            if (!p.activeItems.Contains(box) && !p.passiveItems.Contains(box)) return; // ya no lo tiene: no se destruye, no hay efecto
            DiscardOwnedItem(p, box);
        }
        p.unlimitedLootPlays = true;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    /// <summary>Blank Card: la próxima carta de Loot (no trinket) que juegue 'p' este turno se copia.</summary>
    internal void ActivateBlankCard(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        p.blankCardPending = true;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    /// <summary>Al resolverse una carta de Loot de un solo uso con Blank Card preparada: la copia entra como el siguiente eslabón (no cancelable).</summary>
    private void TryBlankCardCopy(PlayerData player, CardData card, TargetSelection selection)
    {
        if (player == null || card == null || !player.blankCardPending) return;
        if (card.cardType != CardType.Loot || !card.isSingleUse || card.sourceScriptableObject == null) return; // los trinkets no se copian
        player.blankCardPending = false;
        OnPlayerLootStateChanged?.Invoke(player);
        var so = card.sourceScriptableObject;
        var link = new ChainLink
        {
            kind = ChainLinkKind.Trigger, owner = player, card = card,
            label = $"Blank Card: copia de {card.cardName}"
        };
        link.resolve = () =>
        {
            if (selection != null && selection.targetType == TargetType.Monster && !IsMonsterInPlay(selection.targetMonsterCard)) return false;
            so.ExecuteEffects(player, this, selection);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Belly Button

    /// <summary>"Puedes recargar tu personaje".</summary>
    internal void RechargeCharacter(PlayerData p)
    {
        if (p == null || p.characterAbilityReady || NetworkPrototypeHelper.IsRemoteClient) return;
        p.characterAbilityReady = true;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    // ---------------------------------------------------------------- Baby Haunt

    /// <summary>'owner' le da 'item' a otro jugador (elige en el tablero; sin elegir a tiempo, al azar).</summary>
    internal void GiveItemToOtherPlayer(PlayerData owner, CardData item)
    {
        if (owner == null || item == null || players == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var cands = new List<PlayerData>();
        foreach (var o in players) if (o != null && o != owner) cands.Add(o);
        if (cands.Count == 0) return;
        System.Action<PlayerData> give = to =>
        {
            if (to == null || (!owner.activeItems.Contains(item) && !owner.passiveItems.Contains(item))) return;
            TransferItem(owner, to, item);
        };
        if (cands.Count == 1) { give(cands[0]); return; }
        BeginPlayerPick(owner, cands, idx => give(cands[idx >= 0 && idx < cands.Count ? idx : Random.Range(0, cands.Count)]));
    }

    // ---------------------------------------------------------------- Bob's Brain

    /// <summary>'source' causa 'amount' de daño a un monstruo que elige en el tablero (si solo hay uno, a ese; sin elegir a tiempo, al azar).</summary>
    internal void DealDamageToMonsterChoice(PlayerData source, int amount)
    {
        if (source == null || amount <= 0 || NetworkPrototypeHelper.IsRemoteClient || MonsterSlotManager.Instance == null) return;
        var slots = MonsterSlotManager.Instance.GetAllSlots();
        if (slots == null) return;
        var valid = new List<int>();
        for (int i = 0; i < slots.Count && i < 16; i++)
        {
            var s = slots[i];
            if (s == null || !s.HasMonster()) continue;
            var m = s.GetMonsterData();
            if (IsMonsterLike(m)) valid.Add(i); // Gus (habitación atacable) también cuenta como monstruo
        }
        if (valid.Count == 0) return;
        System.Action<int> hit = si =>
        {
            var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            if (all == null || si < 0 || si >= all.Count || all[si] == null || !all[si].HasMonster()) return;
            MonsterSlotManager.Instance.DamageMonster(all[si], amount);
        };
        if (valid.Count == 1) { hit(valid[0]); return; }
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(source, ChoiceSetMonster, mask, idx => hit(valid.Contains(idx) ? idx : valid[Random.Range(0, valid.Count)]));
    }

    // ---------------------------------------------------------------- Maldiciones ocultas en la tienda (Baby Haunt)

    /// <summary>Servidor: una maldición oculta que aparece en la tienda se esfuma (humo) y vuelve al mazo de Tesoros. (slot, cardId)</summary>
    public event System.Action<int, int> OnShopCurseBounce;
    private readonly HashSet<CardData> _shopCurseBouncing = new HashSet<CardData>();
    private const float ShopCurseShowSeconds = 1.0f, ShopCurseSmokeSeconds = 0.7f;

    /// <summary>Servidor (cada frame): las maldiciones ocultas solo se consiguen comprando la cima del mazo; si salen en la tienda, rebotan.</summary>
    /// <summary>Se activa al empezar el primer turno (StartPlayerTurn); se apaga al armar una partida nueva.</summary>
    internal bool ShopCursesArmed;

    private void CheckShopHiddenCurses()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || shopRevealed == null) return;
        // Recién con la partida empezada (primer turno): durante el armado los clientes todavía no tienen su tienda lista
        // y se perdían la animación y el cambio (la tienda quedaba distinta para los demás)
        if (!ShopCursesArmed || SetupIntroRunning) return;
        for (int i = 0; i < shopRevealed.Count; i++)
        {
            var c = shopRevealed[i];
            if (c == null || !c.hiddenCurse || _shopCurseBouncing.Contains(c)) continue;
            _shopCurseBouncing.Add(c);
            StartCoroutine(ShopCurseBounceRoutine(c));
        }
    }

    private System.Collections.IEnumerator ShopCurseBounceRoutine(CardData c)
    {
        yield return new WaitForSeconds(ShopCurseShowSeconds); // primero se ve en la tienda
        int idx = shopRevealed.IndexOf(c);
        if (idx < 0) { _shopCurseBouncing.Remove(c); yield break; }
        OnShopCurseBounce?.Invoke(idx, c.cardId);
        PlayShopCurseBounceLocal(idx, c);
        yield return new WaitForSeconds(ShopCurseSmokeSeconds);
        idx = shopRevealed.IndexOf(c);
        if (idx < 0) { _shopCurseBouncing.Remove(c); yield break; }
        // Sin otro tesoro con el que reemplazarla (solo quedan maldiciones ocultas): se queda, para no rebotar sin fin
        bool anyOther = treasureDeck.Exists(x => x != null && !x.hiddenCurse) || treasureDiscard.Exists(x => x != null && !x.hiddenCurse);
        if (!anyOther) yield break;
        var replacement = DrawTopTreasure();         // primero la reposición (así no vuelve a salir ella misma)
        treasureDeck.Insert(Random.Range(0, treasureDeck.Count + 1), c); // vuelve al mazo en una posición al azar
        shopRevealed[idx] = replacement;
        OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));
        _shopCurseBouncing.Remove(c); // si la reposición también es una maldición oculta, CheckShopHiddenCurses la rebota
    }

    /// <summary>Solo visual (cada proceso): humo sobre el espacio de la tienda y la carta vuela de vuelta al mazo de Tesoros.</summary>
    internal void PlayShopCurseBounceLocal(int slotIndex, CardData card)
    {
        var slot = TreasureShopManager.Instance != null ? TreasureShopManager.Instance.GetSlot(slotIndex) : null;
        if (slot == null) return;
        var r = slot.treasureRenderer != null ? slot.treasureRenderer : slot.GetComponentInChildren<SpriteRenderer>();
        if (r == null) return;
        SmokePuffFx.Play(r.bounds, r.sortingLayerID, r.sortingOrder + 20);
        StartCoroutine(ShopCurseFlightRoutine(card, WorldToScreenPoint(r.bounds.center), ShopCurseSmokeSeconds * 0.6f));
        StartCoroutine(HideDuringSmoke(r, ShopCurseSmokeSeconds * 0.6f, ShopCurseSmokeSeconds + 0.25f));
    }

    /// <summary>La carta del espacio desaparece entre el humo (y vuelve a verse cuando ya llegó la reposición).</summary>
    private System.Collections.IEnumerator HideDuringSmoke(SpriteRenderer r, float from, float until)
    {
        yield return new WaitForSeconds(from);
        if (r == null) yield break;
        r.enabled = false;
        yield return new WaitForSeconds(Mathf.Max(0f, until - from));
        if (r != null) r.enabled = true;
    }

    private System.Collections.IEnumerator ShopCurseFlightRoutine(CardData card, Vector2 from, float delay)
    {
        yield return new WaitForSeconds(delay); // sale de entre el humo
        AudioManager.Play(GameAudioHooks.SfxToDeck, 0.9f, 0.05f, 0.08f); // viaja al mazo
        RectTransform layer = animationLayer;
        if (layer == null && playerHandUI != null)
        {
            var canvas = playerHandUI.GetComponentInParent<Canvas>();
            if (canvas != null) layer = canvas.transform as RectTransform;
        }
        var to = TryGetDeckScreenPosition(DeckType.Treasure);
        Sprite sprite = card != null && card.frontSprite != null ? card.frontSprite : (card != null && !string.IsNullOrEmpty(card.frontSpritePath) ? Resources.Load<Sprite>(card.frontSpritePath) : null);
        if (layer == null || !to.HasValue || sprite == null) yield break;
        Vector2 size = animCardSize;
        var prefabRect = cardPrefab != null ? cardPrefab.GetComponent<RectTransform>() : null;
        if (usePrefabSizeForAnim && prefabRect != null && prefabRect.sizeDelta != Vector2.zero) size = prefabRect.sizeDelta * prefabSizeAnimScale;
        var temp = new GameObject("ShopCurseFlight", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(CanvasGroup));
        var rt = temp.GetComponent<RectTransform>();
        rt.SetParent(layer, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        var img = temp.GetComponent<UnityEngine.UI.Image>();
        img.sprite = sprite; img.raycastTarget = false;
        var cg = temp.GetComponent<CanvasGroup>();
        var cv = layer.GetComponentInParent<Canvas>();
        Camera cam = cv != null && cv.renderMode != RenderMode.ScreenSpaceOverlay ? cv.worldCamera : null;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, from, cam, out var p0)
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, to.Value, cam, out var p1))
        {
            rt.anchoredPosition = p0;
            const float dur = 0.55f;
            float t = 0f;
            while (t < dur && temp != null)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / dur);
                float e = k * k * (3f - 2f * k);
                rt.anchoredPosition = Vector2.Lerp(p0, p1, e);
                rt.localScale = Vector3.one * Mathf.Lerp(1f, 0.85f, e);
                cg.alpha = k < 0.85f ? 1f : Mathf.InverseLerp(1f, 0.85f, k);
                yield return null;
            }
        }
        if (temp != null) Destroy(temp);
    }

    // ================================================================ Lote 2 de tesoros (Bum-Bo!, Champion Belt, Crystal Ball, Compost, Chaos...)

    internal const int KindContractDestroy = 25; // Contract from Below: objeto propio a destruir (tablero)
    internal const int KindContractSteal = 26;   // Contract from Below: objeto de otro jugador a robar (tablero)
    internal const int KindChaosDestroyItem = 27; // Chaos Card: objeto a destruir (tablero)
    internal const int KindChaosKillPlayer = 28;  // Chaos Card: jugador a matar (tablero)
    internal const int KindChaosSoul = 29;        // Chaos Card: alma a destruir (panel)
    internal const int KindCheeseGrater = 30;     // Cheese Grater: carta revelada → ¿al descarte?
    internal const int ChoiceSetChaosCard = 10, ChoiceSetCrystalBall = 11, ChoiceSetMonsterKill = 12;

    // ---------------------------------------------------------------- Bum-Bo! / Champion Belt

    /// <summary>Bum-Bo!: si 'player' tiene un objeto que convierte monedas en niveles, la ganancia se vuelve contadores. Devuelve true si la absorbió.</summary>
    private bool TryCoinsToCounters(PlayerData player, int amount)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || player == null || amount <= 0) return false;
        CardData bumbo = null;
        foreach (var c in OwnedItems(player)) if (c.coinsBecomeCounters) { bumbo = c; break; }
        if (bumbo == null) return false;
        // La animación de monedas preparada para esta ganancia ya no aplica
        pendingCoinAnimStartScreenPos = null;
        pendingCoinShouldDelay = false;
        pendingCoinWaitForDiscard = false;
        pendingCoinPlayer = null;
        pendingCoinAmount = 0;
        AddCounters(player, bumbo, amount);
        RefreshBoardItems(player);
        OnItemsChanged?.Invoke(player);
        OnCoinsToItem?.Invoke(player, bumbo, amount); // los clientes reproducen el vuelo de monedas hacia la carta
        PlayCoinsToItemVisual(player, bumbo, amount);
        return true;
    }

    /// <summary>Bum-Bo!: las monedas ganadas vuelan a la carta (no al contador de monedas). playerIndex, cardId, cantidad.</summary>
    public event System.Action<PlayerData, CardData, int> OnCoinsToItem;

    internal void PlayCoinsToItemVisual(PlayerData player, CardData item, int amount)
    {
        if (CoinGainAnimator.Instance != null) CoinGainAnimator.Instance.PlayCoinsToItem(player, item, amount);
    }

    /// <summary>Ataques adicionales que dan los objetos de 'p' en su turno (Champion Belt +1; Bum-Bo! nivel 25+: ilimitados).</summary>
    private int ExtraAttacksFromItems(PlayerData p)
    {
        int n = 0;
        foreach (var c in OwnedItems(p))
        {
            n += Mathf.Max(0, c.extraAttacksPerTurn);
            if (c.unlimitedAttacksAtCounters > 0 && c.counters >= c.unlimitedAttacksAtCounters) n += 99; // "cualquier cantidad de veces"
        }
        return n;
    }

    /// <summary>Servidor (cada frame): suma al jugador activo los ataques extra de sus objetos (también si los consigue a mitad del turno).</summary>
    private void ReconcileExtraAttacks()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null || players.Count == 0) return;
        var p = GetCurrentPlayer();
        if (p == null) return;
        int now = ExtraAttacksFromItems(p);
        if (now <= p.extraAttacksGranted) return; // perder el objeto a mitad del turno no quita ataques ya concedidos
        GrantExtraAttack(p, now - p.extraAttacksGranted);
        p.extraAttacksGranted = now;
    }

    // ---------------------------------------------------------------- Cambion Conception

    /// <summary>Pon contadores iguales al daño recibido; si tiene 6+, quita 6 y gana +1 tesoro.</summary>
    internal void CambionConception(PlayerData p, CardData item, int damage)
    {
        if (p == null || item == null || NetworkPrototypeHelper.IsRemoteClient) return;
        AddCounters(p, item, Mathf.Max(1, damage));
        RefreshBoardItems(p);
        if (item.counters >= 6 && SpendCounters(p, item, 6))
        {
            RefreshBoardItems(p);
            GrantTreasureToPlayer(p);
        }
    }

    // ---------------------------------------------------------------- Curse of the Tower

    internal void DamageEachOtherPlayer(PlayerData source, int amount)
    {
        if (source == null || amount <= 0 || NetworkPrototypeHelper.IsRemoteClient || players == null) return;
        foreach (var o in PlayersInTurnOrder())
            if (o != null && o != source && o.health > 0) ChangePlayerHealth(o, -amount);
    }

    // ---------------------------------------------------------------- Crystal Ball

    private class CrystalPrediction { public PlayerData player; public CardData card; public int number; public int afterSerial; }
    private readonly List<CrystalPrediction> _crystalPredictions = new List<CrystalPrediction>();
    private int _rollSerial;

    internal void BeginCrystalBall(PlayerData p, CardData card)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        BeginChoice(p, ChoiceSetCrystalBall, 6, idx =>
        {
            int n = idx >= 0 && idx < 6 ? idx + 1 : Random.Range(1, 7);
            _crystalPredictions.Add(new CrystalPrediction { player = p, card = card, number = n, afterSerial = _rollSerial });
            Debug.Log($"[Crystal Ball] {p.playerName} predice un {n} en la próxima tirada");
            p.crystalBallNumber = n; // bufo de la bola de cristal (con el número) en su tablero
            OnPlayerLootStateChanged?.Invoke(p);
        });
    }

    /// <summary>Al resolverse una tirada: las predicciones hechas ANTES de tirarla se comprueban (y se gastan, acierten o no).</summary>
    private void CheckCrystalBall(int rollSerial, int value)
    {
        for (int i = _crystalPredictions.Count - 1; i >= 0; i--)
        {
            var pr = _crystalPredictions[i];
            if (rollSerial <= pr.afterSerial) continue; // esta tirada ya estaba hecha cuando eligió el número
            _crystalPredictions.RemoveAt(i);
            if (pr.player != null && !_crystalPredictions.Exists(x => x.player == pr.player))
            {
                pr.player.crystalBallNumber = 0; // se gastó: quita el bufo
                OnPlayerLootStateChanged?.Invoke(pr.player);
            }
            if (pr.player == null || value != pr.number) continue;
            var who = pr.player;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = who, card = pr.card, label = $"Crystal Ball: ¡acertó el {value}! Lootea 3" };
            link.resolve = () => { GiveLootCards(who, 3); return true; };
            PushChainLink(link);
        }
    }

    // ---------------------------------------------------------------- Compost

    internal void ArmCompost(PlayerData owner)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        owner.compostPending++; // bufo de la mosca en el tablero de quien lo activó
        OnPlayerLootStateChanged?.Invoke(owner);
    }

    /// <summary>¿Si una tirada ya está en la cadena? (Crystal Ball no se puede usar en respuesta a una tirada).</summary>
    internal bool RollOnChain() => Chain != null && Chain.FindRollLinkBelow(null) != null;

    /// <summary>Compost: el próximo looteo (de cualquier jugador) sale de la cima del descarte de Loot: esa carta pasa a la cima del mazo y se roba normalmente.</summary>
    private void TryCompostSwap()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null) return;
        PlayerData owner = null;
        foreach (var o in PlayersInTurnOrder()) if (o != null && o.compostPending > 0) { owner = o; break; }
        if (owner == null) return;
        owner.compostPending--;
        OnPlayerLootStateChanged?.Invoke(owner);
        var pile = GetDiscardPile(CardType.Loot);
        if (pile == null || pile.Count == 0) return; // descarte vacío: lootea normal
        var top = pile[pile.Count - 1];
        pile.RemoveAt(pile.Count - 1);
        lootDeck.Insert(0, top);
        QueueLootFlightFromDiscard(top); // el vuelo del looteo sale del descarte hacia la mano
        OnPileMoved?.Invoke(2, (int)CardType.Loot, top.cardId); // 2 = sale del descarte a una mano (los clientes no animan descarte→mazo)
        RefreshDiscardPileTop(CardType.Loot);
    }

    // ---------------------------------------------------------------- Cheese Grater

    /// <summary>Revela la cima de un mazo (que elige 'p'): la deja en la cima o la pone en el descarte.</summary>
    internal void BeginCheeseGrater(PlayerData p, CardData card)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        BeginChoice(p, ChoiceSetDeck, 2, idx =>
        {
            if (idx < 0) return;
            var deck = DeckFromIndex(idx);
            var top = PeekTopCard(deck);
            if (top == null) return;
            BeginCardDecision(p, top, toDiscard =>
            {
                if (!toDiscard) return;
                var list = GetDeck(deck);
                int ti = deck == DeckType.Treasure ? list.Count - 1 : 0;
                if (list.Count == 0 || list[ti] != top) return; // la cima cambió mientras decidía
                list.RemoveAt(ti);
                GetDiscardPile(top.cardType).Add(top);
                OnPileMoved?.Invoke(0, (int)top.cardType, top.cardId);
                StartCoroutine(Busy(PileMoveVisualRoutine(0, top)));
            }, KindCheeseGrater);
        });
    }

    // ---------------------------------------------------------------- Chaos

    /// <summary>Chaos: cada jugador le da su mano al jugador de su izquierda (el ANTERIOR en el orden de turno).</summary>
    internal void BeginChaosHands()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null) return;
        StartCoroutine(Busy(ChaosHandsRoutine()));
    }

    private System.Collections.IEnumerator ChaosHandsRoutine()
    {
        var order = new List<PlayerData>();
        foreach (var p in players) if (p != null) order.Add(p);
        int n = order.Count;
        if (n < 2) yield break;
        var snap = new List<List<CardData>>();
        foreach (var p in order) snap.Add(new List<CardData>(p.hand));
        for (int i = 0; i < n; i++)
            foreach (var c in snap[i]) RemoveFromHand(order[i], c);
        // Animación: de cada mano sale una ráfaga de cartas boca abajo hacia el jugador anterior, todas a la vez
        int maxCards = 0;
        foreach (var h in snap) maxCards = Mathf.Max(maxCards, Mathf.Min(h.Count, 6));
        for (int k = 0; k < maxCards; k++)
        {
            for (int i = 0; i < n; i++)
            {
                if (snap[i].Count <= k) continue;
                var to = order[(i - 1 + n) % n];
                OnHandToHandFlight?.Invoke(order[i].playerId, to.playerId);
                PlayHandToHandFlight(order[i].playerId, to.playerId);
            }
            yield return new WaitForSeconds(0.1f);
        }
        yield return new WaitForSeconds(HandFlightWait);
        for (int i = 0; i < n; i++)
        {
            var to = order[(i - 1 + n) % n];
            foreach (var c in snap[i]) AddToHand(to, c);
        }
    }

    // ---------------------------------------------------------------- Contract from Below

    /// <summary>Objetos propios destruibles para pagar Contract from Below: no cuentan las maldiciones ocultas ni el propio contrato.</summary>
    private List<CardData> DestroyableOwnItems(PlayerData p) => GetDonatableItems(p, null).FindAll(c => !c.hiddenCurse && !IsContractFromBelow(c));

    private static bool IsContractFromBelow(CardData c)
    {
        if (c == null || c.abilities == null) return false;
        foreach (var a in c.abilities)
            if (a != null && a.effects != null && a.effects.Exists(e => e is ContractFromBelowEffect)) return true;
        return false;
    }

    private List<KeyValuePair<PlayerData, CardData>> StealableItemsFromOthers(PlayerData p)
    {
        var list = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return list;
        foreach (var o in players)
        {
            if (o == null || o == p) continue;
            foreach (var it in GetDonatableItems(o, null)) if (!it.hiddenCurse) list.Add(new KeyValuePair<PlayerData, CardData>(o, it));
        }
        return list;
    }

    /// <summary>¿Puede pagar "destruye 2 objetos que controles" y hay algo que robar?</summary>
    internal bool CanUseContractFromBelow(PlayerData p) => p != null && DestroyableOwnItems(p).Count >= 2 && StealableItemsFromOthers(p).Count > 0;

    /// <summary>Destruye 2 objetos que controles: roba un objeto no eterno de un jugador.</summary>
    /// <summary>Al resolverse el eslabón (el costo ya se pagó al activar): roba un objeto.</summary>
    internal void BeginContractFromBelow(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        ContractSteal(p);
    }

    /// <summary>Costo de Contract from Below, al activarlo: destruye 2 objetos propios (distintos del contrato); luego 'onPaid' lo pone en la cadena.</summary>
    internal void BeginContractCost(PlayerData p, System.Action onPaid)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient || !CanUseContractFromBelow(p)) return;
        ContractDestroyStep(p, 2, onPaid);
    }

    private void ContractDestroyStep(PlayerData p, int remaining, System.Action onPaid)
    {
        if (remaining <= 0) { onPaid?.Invoke(); return; }
        var own = DestroyableOwnItems(p);
        if (own.Count == 0) { onPaid?.Invoke(); return; }
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var o in own) opts.Add(new KeyValuePair<PlayerData, CardData>(p, o));
        BeginItemPick(p, opts, idx =>
        {
            if (idx < 0 || idx >= own.Count)
            {
                if (remaining == 2) return; // canceló antes de pagar: no pasa nada
                idx = Random.Range(0, own.Count); // ya pagó la mitad: el segundo es obligatorio
            }
            var it = own[idx];
            if (p.activeItems.Contains(it) || p.passiveItems.Contains(it)) DiscardOwnedItem(p, it);
            ContractDestroyStep(p, remaining - 1, onPaid);
        }, KindContractDestroy);
    }

    private void ContractSteal(PlayerData p)
    {
        var opts = StealableItemsFromOthers(p);
        if (opts.Count == 0) return;
        BeginItemPick(p, opts, idx =>
        {
            if (idx < 0 || idx >= opts.Count) idx = Random.Range(0, opts.Count); // robar es obligatorio
            var kv = opts[idx];
            if (!kv.Key.activeItems.Contains(kv.Value) && !kv.Key.passiveItems.Contains(kv.Value)) return;
            TransferItem(kv.Key, p, kv.Value);
        }, KindContractSteal);
    }

    // ---------------------------------------------------------------- Chaos Card

    private List<int> KillableMonsterSlots()
    {
        var valid = new List<int>();
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return valid;
        for (int i = 0; i < slots.Count && i < 16; i++)
        {
            var s = slots[i];
            if (s == null || !s.HasMonster()) continue;
            var m = s.GetMonsterData();
            if (IsMonsterLike(m) && m.monsterKind == MonsterKind.Normal) valid.Add(i);
        }
        return valid;
    }

    private List<KeyValuePair<PlayerData, CardData>> AllDestroyableItems()
    {
        var list = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return list;
        foreach (var o in players)
            if (o != null) foreach (var it in GetDonatableItems(o, null)) if (!it.hiddenCurse) list.Add(new KeyValuePair<PlayerData, CardData>(o, it));
        return list;
    }

    private List<KeyValuePair<PlayerData, CardData>> AllSouls()
    {
        var list = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return list;
        foreach (var o in players)
            if (o != null && o.soulCards != null) foreach (var s in o.soulCards) if (s != null) list.Add(new KeyValuePair<PlayerData, CardData>(o, s));
        return list;
    }

    /// <summary>Chaos Card: destruye esto; si lo haces, elige uno: mata a un jugador / a un monstruo, o destruye un objeto / un alma.</summary>
    internal void BeginChaosCard(PlayerData p, CardData card)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (card != null)
        {
            if (!p.activeItems.Contains(card) && !p.passiveItems.Contains(card)) return; // ya no la tiene: no se destruye, no hay efecto
            DiscardOwnedItem(p, card);
        }
        int mask = 0;
        foreach (var o in players) if (o != null && o.health > 0) { mask |= 1; break; }
        if (KillableMonsterSlots().Count > 0) mask |= 2;
        if (AllDestroyableItems().Count > 0) mask |= 4;
        if (AllSouls().Count > 0) mask |= 8;
        if (mask == 0) return;
        BeginChoice(p, ChoiceSetChaosCard, mask, idx =>
        {
            if (idx < 0 || (mask & (1 << idx)) == 0) return; // sin elegir: no pasa nada
            switch (idx)
            {
                case 0: ChaosKillPlayer(p); break;
                case 1: ChaosKillMonster(p); break;
                case 2: ChaosDestroyItem(p); break;
                case 3: ChaosDestroySoul(p); break;
            }
        });
    }

    private void ChaosKillPlayer(PlayerData p)
    {
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o.health > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(p, opts, i => { if (i >= 0 && i < opts.Count) KillPlayer(opts[i]); }, KindChaosKillPlayer);
    }

    private void ChaosKillMonster(PlayerData p)
    {
        var valid = KillableMonsterSlots();
        if (valid.Count == 0) return;
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(p, ChoiceSetMonsterKill, mask, si =>
        {
            if (!valid.Contains(si)) return;
            var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            if (all == null || si >= all.Count || all[si] == null || !all[si].HasMonster()) return;
            var m = all[si].GetMonsterData();
            if (m != null) { m.health = 0; all[si].UpdateHealthDisplay(); }
            MonsterSlotManager.Instance.DefeatMonster(all[si], p); // matar no es daño: no se previene
        });
    }

    private void ChaosDestroyItem(PlayerData p)
    {
        var opts = AllDestroyableItems();
        if (opts.Count == 0) return;
        BeginItemPick(p, opts, idx =>
        {
            if (idx < 0 || idx >= opts.Count) return;
            var kv = opts[idx];
            if (kv.Key.activeItems.Contains(kv.Value) || kv.Key.passiveItems.Contains(kv.Value)) DiscardOwnedItem(kv.Key, kv.Value);
        }, KindChaosDestroyItem);
    }

    private void ChaosDestroySoul(PlayerData p)
    {
        var souls = AllSouls();
        if (souls.Count == 0) return;
        var cards = new List<CardData>();
        foreach (var kv in souls) cards.Add(kv.Value);
        BeginCardPick(p, cards, idx =>
        {
            if (idx < 0 || idx >= souls.Count) return;
            var kv = souls[idx];
            if (!kv.Key.soulCards.Contains(kv.Value)) return;
            DestroySoul(kv.Key, kv.Value);
        }, KindChaosSoul);
    }
}
