using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;

/// <summary>Tesoros del lote H: Restock, Remote Detonator, Razor Blade, Potato Peeler, Placebo, Pay To Play, Pandora's Box.</summary>
public partial class GameManager
{
    internal const int KindRazorBlade = 45;      // Razor Blade: jugador que recibe 1 de daño
    internal const int KindDetonatorVote = 46;   // Remote Detonator: voto de un jugador (tablero)
    internal const int KindPayToPlay = 47;       // Pay To Play: objeto que se roba (tablero)
    internal const int KindRestock = 48;         // Restock: objeto de la tienda al descarte (tablero, repetible)
    internal const int KindPlaceboAbility = 77;  // Placebo / ? Card: el objeto copiado tiene varias habilidades ↷ → se elige en su carta
    internal const int KindPlacebo = 49;         // Placebo: objeto cuya habilidad ↷ se copia (tablero)

    // ---------------------------------------------------------------- Restock

    private List<int> RestockSlots()
    {
        var list = new List<int>();
        if (shopRevealed == null) return list;
        for (int s = 0; s < shopRevealed.Count; s++) if (shopRevealed[s] != null) list.Add(s);
        return list;
    }

    /// <summary>Restock: al inicio de tu turno, puedes poner cualquier cantidad de objetos de la tienda en el descarte (de a uno; clic derecho: terminar).</summary>
    internal void BeginRestock(PlayerData owner)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        if (RestockSlots().Count == 0) return;
        StartCoroutine(Busy(RestockRoutine(owner)));
    }

    private IEnumerator RestockRoutine(PlayerData owner)
    {
        var slots = RestockSlots();
        if (slots.Count == 0) yield break;
        int mask = -1; bool answered = false;
        var first = shopRevealed[slots[0]];
        _cardDecision = new CardDecision
        {
            player = owner, card = first, itemOptions = new List<KeyValuePair<PlayerData, CardData>>(), shopSlotOptions = slots,
            onPick = m => { mask = m; answered = true; }, kind = KindRestock, deadline = GameClock.Now + CardDecisionTimeoutSeconds
        };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, first, true);
        ShowCardDecisionLocal(owner, first, KindRestock, null, null, _cardDecision.itemOptions, CardDecisionOptionIds);
        while (!answered && _cardDecision != null) yield return null;
        if (mask <= 0) yield break; // no eligió ninguno (o se agotó el tiempo)
        // Todos los marcados se descartan a la vez (vuelan juntos al descarte) y sus espacios se reponen
        for (int i = 0; i < slots.Count && i < 30; i++)
            if ((mask & (1 << i)) != 0) DiscardShopSlot(slots[i]);
        yield return new WaitForSeconds(slideDuration + 0.25f);
    }

    /// <summary>Pone el objeto de un espacio de la tienda en el descarte de Tesoros y repone el espacio.</summary>
    private void DiscardShopSlot(int s)
    {
        if (shopRevealed == null || s < 0 || s >= shopRevealed.Count || shopRevealed[s] == null) return;
        var card = shopRevealed[s];
        GetDiscardPile(CardType.Treasure).Add(card);
        OnPileMoved?.Invoke(PileModeShopSlot + s, (int)CardType.Treasure, card.cardId);
        StartCoroutine(PileMoveVisualRoutine(PileModeShopSlot + s, card, CardType.Treasure));
        shopRevealed[s] = DrawTopTreasure();
        OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));
    }

    /// <summary>Modo de movimiento de pila (OnPileMoved): 10 + espacio = de un espacio de la tienda al descarte.</summary>
    internal const int PileModeShopSlot = 10;

    /// <summary>Posición en pantalla de un espacio de la tienda (vuelo de Restock).</summary>
    private Vector2? ShopSlotScreenPos(int s)
    {
        var mgr = TreasureShopManager.Instance;
        var slot = mgr != null ? mgr.GetSlot(s) : null;
        var cam = Camera.main;
        if (slot == null || cam == null) return null;
        return (Vector2)cam.WorldToScreenPoint(slot.transform.position);
    }

    // ---------------------------------------------------------------- Remote Detonator

    /// <summary>Opciones de voto: objetos NO eternos en juego (de cualquier jugador) + objetos de la tienda, como códigos de red
    /// (objeto: EncodeItemOption ≥ 0; tienda: EncodeShopOption ≤ -2).</summary>
    private List<int> DetonatorOptionCodes()
    {
        var codes = new List<int>();
        if (players != null)
            foreach (var o in players)
            {
                if (o == null) continue;
                foreach (var c in o.activeItems) if (c != null && c.cardType != CardType.Soul && !c.hiddenCurse && !c.isEternal) codes.Add(EncodeItemOption(o, c));
                foreach (var c in o.passiveItems) if (c != null && c.cardType != CardType.Soul && !c.hiddenCurse && !c.isEternal) codes.Add(EncodeItemOption(o, c));
            }
        if (shopRevealed != null)
            for (int s = 0; s < shopRevealed.Count; s++)
                if (shopRevealed[s] != null && !shopRevealed[s].hiddenCurse && !shopRevealed[s].isEternal) codes.Add(EncodeShopOption(s));
        return codes;
    }

    internal bool HasDetonatorTarget() => DetonatorOptionCodes().Count > 0;

    internal const int DetonatorAbstain = int.MaxValue; // clic derecho: no vota

    /// <summary>Hay una votación de Remote Detonator en curso (la cadena se oculta).</summary>
    public bool DetonatorVoteActive { get; private set; }
    private int _voteVoted, _voteTotal;

    /// <summary>Progreso de la votación (votaron, total) para todas las pantallas.</summary>
    public event System.Action<int, int> OnVoteProgress;

    internal void ShowVoteProgressLocal(int voted, int total)
    {
        _voteVoted = voted; _voteTotal = total;
        if (!DetonatorVoteActive || ItemBoardPicker.IsActive || turnAnnouncerUI == null) return; // quien aún vota ve el aviso de elegir
        turnAnnouncerUI.ShowPersistentMessage($"Los jugadores están votando ({voted}/{total})");
    }

    private void BroadcastVoteProgress(int voted, int total)
    {
        OnVoteProgress?.Invoke(voted, total);
        ShowVoteProgressLocal(voted, total);
    }
    private const float DetonatorVoteSeconds = GameClock.NoLimit;
    private Dictionary<PlayerData, int> _detVotes;
    private List<int> _detCodes;

    /// <summary>Se abre (códigos de opciones) o se cierra (null) la votación de Remote Detonator en todas las pantallas.</summary>
    public event System.Action<int[]> OnDetonatorVote;

    /// <summary>Remote Detonator: todos los jugadores votan A LA VEZ por un objeto (en juego o de la tienda); se destruye el más votado. Empate: no pasa nada.</summary>
    internal void BeginRemoteDetonator(PlayerData owner)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        if (!HasDetonatorTarget()) return;
        StartCoroutine(Busy(RemoteDetonatorRoutine(owner)));
    }

    private IEnumerator RemoteDetonatorRoutine(PlayerData owner)
    {
        var voters = new List<PlayerData>();
        foreach (var p in players) if (p != null) voters.Add(p);
        _detCodes = DetonatorOptionCodes();
        _detVotes = new Dictionary<PlayerData, int>();
        var codes = _detCodes.ToArray();
        PauseTurnTimer();
        bool networked = NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.LocalPlayerIndex >= 0;
        DetonatorVoteActive = true;
        if (networked)
        {
            OnDetonatorVote?.Invoke(codes); // cada cliente vota en su pantalla
            BroadcastVoteProgress(0, voters.Count);
            var me = GetPlayer(NetworkGameBridge.Instance.LocalPlayerIndex);
            if (me != null && voters.Contains(me)) BeginDetonatorVoteLocal(codes);
            float end = GameClock.Now + DetonatorVoteSeconds;
            int shown = 0;
            while (_detVotes.Count < voters.Count && GameClock.Now < end)
            {
                if (_detVotes.Count != shown) { shown = _detVotes.Count; BroadcastVoteProgress(shown, voters.Count); }
                yield return null;
            }
        }
        else
        {
            // Una sola pantalla: no se puede votar a la vez, se vota por turnos
            foreach (var v in voters)
            {
                int before = _detVotes.Count;
                BeginDetonatorVoteLocal(codes, v);
                float end = GameClock.Now + DetonatorVoteSeconds;
                while (_detVotes.Count == before && GameClock.Now < end) yield return null;
            }
        }
        BeginDetonatorVoteLocal(null); // cierra la votación aquí (y su aviso)
        OnDetonatorVote?.Invoke(null);
        ItemBoardPicker.CancelIfActive();
        ResumeTurnTimer();
        var votedCodes = new List<int>(_detVotes.Values);
        _detVotes = null; _detCodes = null;

        var tally = new Dictionary<int, int>();
        foreach (var c in votedCodes) if (c != DetonatorAbstain) { tally.TryGetValue(c, out int n); tally[c] = n + 1; }
        if (tally.Count == 0) yield break; // nadie votó

        int best = 0, bestVotes = 0; bool tie = false;
        foreach (var kv in tally)
        {
            if (kv.Value > bestVotes) { best = kv.Key; bestVotes = kv.Value; tie = false; }
            else if (kv.Value == bestVotes) tie = true;
        }

        // Contador rojo con los votos sobre cada objeto votado (en todas las pantallas)
        var bc = new List<int>(); var bn = new List<int>();
        foreach (var kv in tally) { bc.Add(kv.Key); bn.Add(kv.Value); }
        OnVoteBadges?.Invoke(bc.ToArray(), bn.ToArray());
        ShowVoteBadgesLocal(bc.ToArray(), bn.ToArray());
        yield return new WaitForSeconds(VoteBadgeSeconds);
        OnVoteBadges?.Invoke(new int[0], new int[0]); // quitar los contadores ANTES de que el objeto se vaya
        ClearVoteBadges();
        if (tie) yield break; // empate: no ocurre nada

        if (best <= -2)
        {
            int slot = -best - 2;
            if (shopRevealed != null && slot < shopRevealed.Count && shopRevealed[slot] != null && !shopRevealed[slot].isEternal) DiscardShopSlot(slot);
        }
        else
        {
            var kv = DecodeItemOption(best);
            if (kv.Key != null && kv.Value != null && !kv.Value.isEternal && (kv.Key.activeItems.Contains(kv.Value) || kv.Key.passiveItems.Contains(kv.Value)))
                DiscardOwnedItem(kv.Key, kv.Value);
        }
    }

    /// <summary>Servidor: registra el voto (código de opción o DetonatorAbstain) de un jugador.</summary>
    internal void SubmitDetonatorVote(PlayerData p, int code)
    {
        if (_detVotes == null || p == null || _detVotes.ContainsKey(p)) return;
        if (code != DetonatorAbstain && (_detCodes == null || !_detCodes.Contains(code))) code = DetonatorAbstain;
        _detVotes[p] = code;
    }

    /// <summary>Abre la votación en esta pantalla (en el tablero; clic derecho: no votar).</summary>
    internal void BeginDetonatorVoteLocal(int[] codes, PlayerData voterOffline = null)
    {
        if (codes == null)
        {
            DetonatorVoteActive = false;
            ItemBoardPicker.CancelIfActive();
            if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage();
            return;
        }
        DetonatorVoteActive = true;
        var items = new List<KeyValuePair<PlayerData, CardData>>();
        var itemCodes = new List<int>();
        foreach (var c in codes)
        {
            if (c < 0) continue;
            var kv = DecodeItemOption(c);
            if (kv.Key != null && kv.Value != null) { items.Add(kv); itemCodes.Add(c); }
        }
        var shop = DecodeShopOptions(codes);
        string who = voterOffline != null ? $"{voterOffline.playerName}: " : "";
        System.Action<int> send = idx =>
        {
            int code = idx < 0 ? DetonatorAbstain : idx < items.Count ? itemCodes[idx] : idx - items.Count < shop.Count ? EncodeShopOption(shop[idx - items.Count]) : DetonatorAbstain;
            if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.DetonatorVoteServerRpc(code);
            else if (voterOffline != null) SubmitDetonatorVote(voterOffline, code);
            else if (NetworkGameBridge.Instance != null) SubmitDetonatorVote(GetPlayer(NetworkGameBridge.Instance.LocalPlayerIndex), code);
            ShowVoteProgressLocal(_voteVoted, _voteTotal); // ya votó: ve cuántos faltan
        };
        if (!ItemBoardPicker.Begin(items, who + "Remote Detonator: vota por un objeto para destruirlo (clic derecho: no votar)", send, shop)) send(-1);
    }

    private const float VoteBadgeSeconds = 2.6f;
    private static readonly List<GameObject> _voteBadges = new List<GameObject>();

    /// <summary>Remote Detonator: (código de opción, votos) de cada objeto votado; listas vacías = quitar los contadores.</summary>
    public event System.Action<int[], int[]> OnVoteBadges;

    internal void Network_MirrorVoteBadges(int[] codes, int[] counts) => ShowVoteBadgesLocal(codes, counts);

    private void ClearVoteBadges()
    {
        foreach (var g in _voteBadges) if (g != null) Destroy(g);
        _voteBadges.Clear();
    }

    private void ShowVoteBadgesLocal(int[] codes, int[] counts)
    {
        ClearVoteBadges();
        if (codes == null || counts == null) return;
        for (int i = 0; i < codes.Length && i < counts.Length; i++)
        {
            if (codes[i] <= -2)
            {
                var slot = TreasureShopManager.Instance != null ? TreasureShopManager.Instance.GetSlot(-codes[i] - 2) : null;
                if (slot != null && slot.treasureRenderer != null) CreateVoteBadge(slot.treasureRenderer, counts[i]);
                continue;
            }
            var kv = DecodeItemOption(codes[i]);
            if (kv.Key == null || kv.Value == null || UIRegistry.Instance == null) continue;
            if (!UIRegistry.Instance.TryGetPlayerBoard(kv.Key.playerId, out var board) || board == null) continue;
            foreach (var pv in board.GetComponentsInChildren<PlayerItemPreview>(true))
                if (pv != null && pv.Card != null && (ReferenceEquals(pv.Card, kv.Value) || pv.Card.cardId == kv.Value.cardId))
                {
                    var sr = pv.GetComponent<SpriteRenderer>();
                    if (sr == null) sr = pv.GetComponentInChildren<SpriteRenderer>();
                    if (sr != null) CreateVoteBadge(sr, counts[i]);
                    break;
                }
        }
    }

    /// <summary>Círculo rojo con el número de votos sobre el objeto (sigue a la carta; se quita antes de destruirla).</summary>
    private void CreateVoteBadge(SpriteRenderer sr, int count)
    {
        var b = sr.bounds;
        float diameter = Mathf.Min(b.size.x, b.size.y) * 0.55f;
        var go = new GameObject("VoteBadge");
        go.transform.position = new Vector3(b.center.x, b.center.y, sr.transform.position.z - 1f);
        go.transform.SetParent(sr.transform, true); // si la carta se mueve o desaparece, el contador va con ella
        go.transform.rotation = Quaternion.identity;
        var ls = sr.transform.lossyScale;
        var unit = new Vector3(1f / Mathf.Max(0.0001f, Mathf.Abs(ls.x)), 1f / Mathf.Max(0.0001f, Mathf.Abs(ls.y)), 1f);
        var circleGO = new GameObject("Circle");
        circleGO.transform.SetParent(go.transform, false);
        circleGO.transform.localScale = new Vector3(diameter, diameter, 1f);
        circleGO.transform.localPosition = new Vector3(0f, 0f, 0.01f);
        var circle = circleGO.AddComponent<SpriteRenderer>();
        circle.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        circle.color = new Color(0.85f, 0.08f, 0.08f, 0.95f);
        circle.sortingLayerID = sr.sortingLayerID;
        circle.sortingOrder = sr.sortingOrder + 40;
        var tmp = go.AddComponent<TextMeshPro>();
        tmp.text = count.ToString();
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = Color.white;
        tmp.fontSize = Mathf.Max(2f, diameter * 7f);
        tmp.rectTransform.sizeDelta = new Vector2(diameter * 2f, diameter * 2f);
        tmp.sortingLayerID = sr.sortingLayerID;
        tmp.sortingOrder = sr.sortingOrder + 41;
        go.transform.localScale = Vector3.zero;
        go.transform.DOScale(unit, 0.3f).SetEase(Ease.OutBack).SetLink(go);
        _voteBadges.Add(go);
        Destroy(go, VoteBadgeSeconds + 3f); // seguro por si no llega el aviso de quitarlo
    }

    // ---------------------------------------------------------------- Razor Blade

    /// <summary>Razor Blade: causa 1 de daño a un jugador (cualquiera).</summary>
    internal void BeginRazorBlade(PlayerData owner)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        var opts = new List<PlayerData>();
        foreach (var p in players) if (p != null && p.health > 0) opts.Add(p);
        if (opts.Count == 0) return;
        BeginPlayerPick(owner, opts, i => { if (i >= 0 && i < opts.Count && opts[i].health > 0) ChangePlayerHealth(opts[i], -1); }, KindRazorBlade);
    }

    // ---------------------------------------------------------------- Potato Peeler

    /// <summary>Potato Peeler: pon la carta de la cima de cada mazo (Loot, Tesoros, Monstruos) en el descarte.</summary>
    internal void BeginPotatoPeeler()
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        StartCoroutine(Busy(PotatoPeelerRoutine()));
    }

    private IEnumerator PotatoPeelerRoutine()
    {
        foreach (var deck in new[] { DeckType.Loot, DeckType.Treasure, DeckType.Monster, DeckType.Room })
        {
            var list = GetDeck(deck);
            if (list == null || list.Count == 0) continue;
            int ti = deck == DeckType.Treasure ? list.Count - 1 : 0;
            var top = list[ti];
            if (top == null) continue;
            list.RemoveAt(ti);
            if (deck == DeckType.Treasure) ResetItemForPlay(top);
            // Cada carta va al descarte de SU mazo (un evento o maldición del mazo de Monstruos va al descarte de Monstruos)
            var pileType = deck == DeckType.Treasure ? CardType.Treasure : deck == DeckType.Monster ? CardType.Monster : deck == DeckType.Room ? CardType.Room : CardType.Loot;
            GetDiscardPile(pileType).Add(top);
            OnPileMoved?.Invoke(0, (int)pileType, top.cardId);
            StartCoroutine(PileMoveVisualRoutine(0, top, pileType));
            yield return new WaitForSeconds(0.45f);
        }
        yield return new WaitForSeconds(slideDuration);
    }

    // ---------------------------------------------------------------- Pay To Play

    private List<KeyValuePair<PlayerData, CardData>> PayToPlayOptions(PlayerData owner)
    {
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return opts;
        foreach (var o in players)
        {
            if (o == null || o == owner || o.health <= 0 || IsRoundOneDead(o)) continue; // muerto (p. ej. en esta misma cadena): ya no es objetivo
            foreach (var c in GetDonatableItems(o, null)) if (!c.hiddenCurse && !IsCurse(c)) opts.Add(new KeyValuePair<PlayerData, CardData>(o, c));
        }
        return opts;
    }

    internal bool HasPayToPlayTarget(PlayerData owner) => PayToPlayOptions(owner).Count > 0;

    /// <summary>Pay To Play: roba un objeto no eterno que controle otro jugador.</summary>
    internal void BeginPayToPlay(PlayerData owner)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        var opts = PayToPlayOptions(owner);
        if (opts.Count == 0) return;
        BeginItemPick(owner, opts, idx =>
        {
            if (idx < 0 || idx >= opts.Count) return;
            var kv = opts[idx];
            if (!kv.Key.activeItems.Contains(kv.Value) && !kv.Key.passiveItems.Contains(kv.Value)) return;
            TransferItem(kv.Key, owner, kv.Value);
        }, KindPayToPlay);
    }

    // ---------------------------------------------------------------- Pandora's Box

    /// <summary>Pandora's Box: destruye esto; si lo haces, tira: 1: 1¢, 2: 6¢, 3: mata a un monstruo, 4: lootea 3, 5: 9¢, 6: esto se vuelve un alma y la ganas.</summary>
    internal void BeginPandorasBox(PlayerData owner, CardData box)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || box == null) return;
        if (!owner.activeItems.Contains(box) && !owner.passiveItems.Contains(box)) return; // ya no la tiene: no hay efecto
        RollDice(6, v =>
        {
            bool stillOwned = owner.activeItems.Contains(box) || owner.passiveItems.Contains(box);
            if (v == 6)
            {
                if (!stillOwned) return;
                ConvertItemToSoul(owner, box); // no se destruye: pasa a ser un alma suya
                OnItemStateChanged?.Invoke(owner, box);
                RefreshBoardItems(owner);
                return;
            }
            if (stillOwned) DiscardOwnedItem(owner, box);
            switch (v)
            {
                case 1: ChangePlayerCoins(owner, 1); break;
                case 2: ChangePlayerCoins(owner, 6); break;
                case 3: ChaosKillMonster(owner); break;
                case 4: GiveLootCards(owner, 3); break;
                case 5: ChangePlayerCoins(owner, 9); break;
            }
        }, owner);
    }

    // ---------------------------------------------------------------- Placebo

    /// <summary>Habilidad ↷ que Placebo puede copiar: no las que ponen contadores ("pon un contador sobre esto").</summary>
    private static bool IsPlaceboAbility(ItemAbility a) =>
        a != null && a.activationType == ItemActivationType.Active && (a.effects == null || !a.effects.Exists(e => e is AddCounterEffect));

    private static bool HasTapAbility(CardData c)
    {
        if (c == null) return false;
        if (c.abilities != null && c.abilities.Count > 0) return c.abilities.Exists(IsPlaceboAbility);
        if (c.itemActivationType != ItemActivationType.Active) return false;
        var fx = c.sourceScriptableObject != null ? c.sourceScriptableObject.effects : null;
        return fx == null || !fx.Exists(e => e is AddCounterEffect);
    }

    /// <summary>Objetos con habilidad ↷ que se pueden copiar. Placebo: no eternos. ? Card (allowEternal): también los eternos.</summary>
    private List<KeyValuePair<PlayerData, CardData>> PlaceboOptions(bool allowEternal = false)
    {
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return opts;
        foreach (var o in players)
        {
            if (o == null) continue;
            var items = allowEternal ? AllBoardItemsOf(o) : GetDonatableItems(o, null);
            foreach (var c in items)
                if (!IsCurse(c) && !c.hiddenCurse && c.copyOriginal == null && c.cardName != "Placebo" && HasTapAbility(c)) opts.Add(new KeyValuePair<PlayerData, CardData>(o, c));
        }
        return opts;
    }

    private static List<CardData> AllBoardItemsOf(PlayerData o)
    {
        var list = new List<CardData>();
        foreach (var c in o.activeItems) if (c != null && c.cardType != CardType.Soul) list.Add(c);
        foreach (var c in o.passiveItems) if (c != null && c.cardType != CardType.Soul) list.Add(c);
        return list;
    }

    private List<int> PlaceboShopOptions(bool allowEternal = false)
    {
        var list = new List<int>();
        if (shopRevealed == null) return list;
        for (int s = 0; s < shopRevealed.Count; s++)
        {
            var c = shopRevealed[s];
            if (c != null && (allowEternal || !c.isEternal) && !c.hiddenCurse && !IsCurse(c) && c.cardName != "Placebo" && HasTapAbility(c)) list.Add(s);
        }
        return list;
    }

    internal bool HasPlaceboTarget(bool allowEternal = false) => PlaceboOptions(allowEternal).Count > 0 || PlaceboShopOptions(allowEternal).Count > 0;

    /// <summary>Placebo: elige un objeto no eterno con habilidad ↷ y hace ESE efecto como Placebo (Placebo no cambia: se ve su carta).</summary>
    internal void BeginPlacebo(PlayerData owner, CardData placebo, bool asLoot = false)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || placebo == null) return;
        var opts = PlaceboOptions(asLoot); // ? Card: también objetos eternos
        var shopSlots = PlaceboShopOptions(asLoot);
        int total = opts.Count + shopSlots.Count;
        if (total == 0) return;
        var first = opts.Count > 0 ? opts[0].Value : shopRevealed[shopSlots[0]];
        System.Action<int> onPick = idx =>
        {
            if (idx < 0 || idx >= total) return;
            var src = idx < opts.Count ? opts[idx].Value : shopRevealed[shopSlots[idx - opts.Count]];
            if (src == null) return;
            UsePlaceboCopiedAbility(owner, placebo, src, asLoot);
        };
        _cardDecision = new CardDecision { player = owner, card = first, itemOptions = opts, shopSlotOptions = shopSlots, onPick = onPick, kind = KindPlacebo, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, first, true);
        ShowCardDecisionLocal(owner, first, KindPlacebo, null, null, opts, CardDecisionOptionIds);
    }

    /// <summary>Efectos de la habilidad ↷ que Placebo copia de 'src'.</summary>
    private static List<CardEffect> PlaceboEffectsOf(CardData src, int abilityIdx = -1)
    {
        if (src.abilities != null && src.abilities.Count > 0)
        {
            var ab = abilityIdx >= 0 && abilityIdx < src.abilities.Count && IsPlaceboAbility(src.abilities[abilityIdx]) ? src.abilities[abilityIdx] : src.abilities.Find(IsPlaceboAbility);
            return ab != null && ab.effects != null ? new List<CardEffect>(ab.effects) : new List<CardEffect>();
        }
        return src.sourceScriptableObject != null && src.sourceScriptableObject.effects != null ? new List<CardEffect>(src.sourceScriptableObject.effects) : new List<CardEffect>();
    }

    /// <summary>¿Se puede hacer ahora la habilidad 'idx' de 'src'? (cada efecto con su CanPlayNow, como al activarla)</summary>
    private bool PlaceboAbilityUsable(CardData src, int idx, PlayerData owner)
    {
        if (src == null || src.abilities == null || idx < 0 || idx >= src.abilities.Count) return false;
        var ab = src.abilities[idx];
        if (ab == null || ab.effects == null) return false;
        foreach (var e in ab.effects) if (e != null && !e.CanPlayNow(this, owner)) return false;
        return true;
    }

    /// <summary>Índices de las habilidades ↷ de 'src' que se pueden copiar (vacío si no usa la lista de habilidades).</summary>
    internal static List<int> PlaceboAbilityIndices(CardData src)
    {
        var list = new List<int>();
        if (src == null || src.abilities == null) return list;
        for (int i = 0; i < src.abilities.Count; i++) if (IsPlaceboAbility(src.abilities[i])) list.Add(i);
        return list;
    }

    /// <summary>Placebo hace el efecto copiado: si pide objetivo, su dueño lo elige; luego entra en la cadena como un eslabón de Placebo.</summary>
    private void UsePlaceboCopiedAbility(PlayerData owner, CardData placebo, CardData src, bool asLoot = false, int abilityIdx = -1)
    {
        // Varias habilidades ↷: se abre la carta copiada y su dueño elige cuál hacer directamente sobre ella (como The Bible); luego entra en la cadena
        if (abilityIdx < 0)
        {
            var all = PlaceboAbilityIndices(src);
            // Solo las que se pueden hacer ahora (p.ej. The Bible: "cancela tu ataque" solo si estás atacando)
            var idxs = all.FindAll(i => PlaceboAbilityUsable(src, i, owner));
            if (idxs.Count == 0) idxs = all;
            // Objeto con VARIAS habilidades en la carta (The Bible): siempre se elige en su preview, aunque solo una se pueda usar ahora.
            // Objeto de un solo efecto: se usa directo, como antes.
            if (src.abilities != null && src.abilities.Count > 1 && idxs.Count > 0)
            {
                int mask = 0;
                foreach (var i in idxs) if (i < 30) mask |= 1 << i;
                _cardDecision = new CardDecision
                {
                    player = owner, card = src, kind = KindPlaceboAbility, choiceExtra = mask, deadline = GameClock.Now + CardDecisionTimeoutSeconds,
                    onPick = i => UsePlaceboCopiedAbility(owner, placebo, src, asLoot, idxs.Contains(i) ? i : idxs.Count > 0 ? idxs[0] : int.MaxValue),
                };
                PauseTurnTimer();
                OnCardDecisionChanged?.Invoke(owner, src, true);
                ShowCardDecisionLocal(owner, src, KindPlaceboAbility, null, null, null, CardDecisionOptionIds);
                return;
            }
        }
        var effects = PlaceboEffectsOf(src, abilityIdx);
        if (effects.Count == 0) return;
        var allowed = new HashSet<TargetType>();
        foreach (var e in effects) if (e != null && e.RequiresTarget) foreach (var t in e.AllowedTargets) allowed.Add(t);
        string label = $"{placebo.cardName}: {src.cardName}";
        // Chat (para todos): qué objeto se copió y, si tiene varias habilidades, cuál se eligió
        string abName = null;
        if (src.abilities != null && src.abilities.Count > 1)
        {
            var ab = abilityIdx >= 0 && abilityIdx < src.abilities.Count ? src.abilities[abilityIdx] : src.abilities.Find(IsPlaceboAbility);
            if (ab != null) abName = !string.IsNullOrEmpty(ab.label) ? ab.label : ab.effects != null && ab.effects.Count > 0 && ab.effects[0] != null ? ab.effects[0].GetDescription() : null;
        }
        LogGame($"{LogName(owner)} usa {LogCardName(placebo.cardName)} para copiar {LogCardName(src.cardName)}{(abName != null ? $": {abName}" : "")}");
        System.Action<TargetSelection> push = sel =>
        {
            // ? Card (asLoot): la copia es la propia carta de Loot (Butter Bean / Pills la cancelan como Loot)
            var link = new ChainLink { kind = asLoot ? ChainLinkKind.Loot : ChainLinkKind.ItemAbility, owner = owner, card = placebo, abilityIndex = -1, target = sel, label = label };
            link.resolve = () =>
            {
                foreach (var e in effects) e?.Execute(owner, placebo, this, sel);
                if (!asLoot) OnItemStateChanged?.Invoke(owner, placebo);
                return true;
            };
            PushChainLink(link);
        };
        if (allowed.Count == 0) { push(null); return; }
        RequestTargetFor(owner, placebo, allowed, sel => { if (sel != null) push(sel); });
    }

    /// <summary>
    /// Pide a 'player' (local o cliente remoto) que elija un objetivo de 'allowed' para un efecto de 'source'.
    /// onChosen(null) si cancela.
    /// </summary>
    internal void RequestTargetFor(PlayerData player, CardData source, HashSet<TargetType> allowed, System.Action<TargetSelection> onChosen)
    {
        if (player == null || allowed == null || allowed.Count == 0) { onChosen?.Invoke(null); return; }
        if (allowed.Contains(TargetType.ChainLink) && !HasChainLinkTargets()) { onChosen?.Invoke(null); return; }
        if (!IsLocalPlayer(player) && NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.RequestRemoteTarget(player, source, allowed, onChosen)) return;
        BeginTargetLocal(source, allowed, onChosen);
    }

    internal void BeginTargetLocal(CardData source, HashSet<TargetType> allowed, System.Action<TargetSelection> onChosen)
    {
        bool done = false;
        System.Action cancel = null;
        cancel = () => { TargetingManager.OnTargetingUserCanceled -= cancel; if (done) return; done = true; onChosen?.Invoke(null); };
        TargetingManager.OnTargetingUserCanceled += cancel;
        SetLinkSelectionSource(source);
        bool ok = BeginTargetSelection(allowed, sel =>
        {
            TargetingManager.OnTargetingUserCanceled -= cancel;
            if (done) return; done = true;
            onChosen?.Invoke(sel);
        });
        if (!ok) cancel();
    }

    /// <summary>Al resolver la habilidad copiada por Placebo, vuelve a ser Placebo (gastado).</summary>
    internal void ConsumeOneShotCopy(PlayerData owner, CardData item)
    {
        if (item == null || !item.copyOneShot || NetworkPrototypeHelper.IsRemoteClient) return;
        _itemCopies.Remove(item);
        ApplyRevertCopy(owner, item);
        if (owner != null) OnItemCopyChanged?.Invoke(owner, item, null);
    }
}
