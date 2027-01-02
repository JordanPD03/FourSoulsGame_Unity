using System.Collections.Generic;
using UnityEngine;

/// <summary>Monstruos del lote de Mom!: efectos "cuando esto muera" que decide el jugador activo.</summary>
public partial class GameManager
{
    internal const int KindMulliboom = 60;     // Mulliboom: jugador que recibe el daño
    internal const int KindMomsEye = 61;       // Mom's Eye: jugador cuya mano se mira
    internal const int KindDeadHandSteal = 62; // Mom's Dead Hand: objeto que se roba
    internal const int ChoiceSetPeep = 21;     // Peep: espacio (no atacado) donde va The Bloat
    internal const int KindRingOfFlies = 63;   // Ring of Flies: jugador al que se le roba una carta de Loot al azar

    // ---------------------------------------------------------------- Rag Man

    /// <summary>Rag Man: después de las recompensas, el jugador activo tira; con 1 o 6 esto vuelve a la cima del mazo de Monstruos (deja de ser un alma).</summary>
    internal void BeginRagManRoll(CardData ragMan, PlayerData killer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || ragMan == null) return;
        var winner = killer ?? GetCurrentPlayer();
        RollDice(6, v =>
        {
            if (v == 1 || v == 6) // vuelve a la cima: el siguiente espacio vacío lo vuelve a sacar, y no da alma
            {
                if (IsMonsterDying(ragMan)) _dyingReturnTop.Add(ragMan); // sigue en su espacio: al terminar la cadena vuelve volando al mazo
                else ReturnMonsterCardToDeckTop(ragMan);
                return;
            }
            int souls = Mathf.Max(ragMan.rewardSoulsMin, ragMan.rewardSoulsMax);
            if (souls > 0 && winner != null) AddSouls(winner, souls, ragMan); // 2-5: ahora sí se gana el alma
        }, GetCurrentPlayer());
    }

    // ---------------------------------------------------------------- Monstruos muertos con efecto "al morir"

    /// <summary>Monstruos muertos que siguen en su espacio hasta que su efecto "al morir" se resuelva (Rag Man, Psy Horf...).</summary>
    private readonly HashSet<CardData> _dyingMonsters = new HashSet<CardData>();
    /// <summary>De esos, los que al terminar vuelven a la cima del mazo (Rag Man con 1 o 6).</summary>
    private readonly HashSet<CardData> _dyingReturnTop = new HashSet<CardData>();

    internal bool IsMonsterDying(CardData m) => m != null && (_dyingMonsters.Contains(m) || IsRoomMonsterDying(m) || IsItemMonsterDying(m)); // Gus muerto: espera a que se revele otra habitación

    /// <summary>¿Se queda en su espacio hasta resolver su efecto al morir? (no si su alma se entrega ya: la carta vuela a las almas)</summary>
    internal bool ShouldHoldDyingMonster(CardData m, bool soulsGivenNow) =>
        !NetworkPrototypeHelper.IsRemoteClient && m != null && m.onDeathEffects != null && m.onDeathEffects.Count > 0 && !soulsGivenNow;

    /// <summary>Servidor: el monstruo muerto queda en su espacio (sin vida, no se puede atacar ni dañar); cuando la cadena termina
    /// (su efecto ya se resolvió, con tiradas y elecciones incluidas) se va: al descarte, o de vuelta al mazo; y se repone el espacio.</summary>
    internal void HoldDyingMonster(MonsterSlot slot, CardData m, bool givesNoSouls)
    {
        if (m == null || slot == null) return;
        _dyingMonsters.Add(m);
        StartCoroutine(FinishDyingMonster(slot, m, givesNoSouls));
    }

    /// <summary>Servidor → clientes: vuelo "inverso al reparto" (slot, cardId).</summary>
    public event System.Action<int, int> OnMonsterReturnToDeckFlight;

    private System.Collections.IEnumerator FinishDyingMonster(MonsterSlot slot, CardData m, bool givesNoSouls)
    {
        // Sale del espacio apenas termina la cadena (su efecto ya se resolvió), sin esperar a la pregunta de cambiar de habitación;
        // la reposición del espacio sí espera a esa pregunta (RunWhenChainIdle)
        yield return StartCoroutine(WaitChainIdle(false));
        _specialsInProgress++;
        try
        {
            bool returnTop = _dyingReturnTop.Remove(m);
            _dyingMonsters.Remove(m);
            var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            int si = slots != null ? slots.IndexOf(slot) : -1;
            bool inSlot = slot != null && slot.HasMonster() && slot.GetMonsterData() == m;
            float wait = 0.15f;
            if (returnTop || (givesNoSouls && m.deathReturnDepth > 0))
            {
                if (inSlot && si >= 0)
                {
                    OnMonsterReturnToDeckFlight?.Invoke(si, m.cardId); // antes del cambio del espacio: los clientes aún ven la carta
                    PlayMonsterReturnToDeckLocal(si, m);
                    wait = CardDealFx.UndealTime + 0.1f;
                }
                if (returnTop) ReturnMonsterCardToDeckTop(m); else ReturnDeadMonsterToDeck(m);
            }
            else if (givesNoSouls) DiscardMonster(m, slot != null ? slot.transform.position : Vector3.zero);
            // (con alma, p. ej. Rag Man con 2-5: la carta ya voló a las almas de quien lo mató)
            if (inSlot)
            {
                if (slot.HasOverlay()) slot.RemoveTopMonsterOnly(); // salió de la cima del mazo encima de otro espacio
                else slot.ClearMonster();
                NotifyMonsterSlotContentChanged(slot);
            }
            yield return new WaitForSeconds(wait); // que llegue al mazo antes de repartir la siguiente (puede ser ella misma)
        }
        finally { _specialsInProgress = Mathf.Max(0, _specialsInProgress - 1); }
        RunWhenChainIdle(() =>
        {
            if (slot == null || slot.HasMonster() || MonsterSlotManager.Instance == null) return;
            MonsterSlotManager.Instance.DrawMonsterToSlot(slot);
            NotifyMonsterSlotContentChanged(slot);
        });
    }

    /// <summary>Solo visual (cada proceso): la carta del espacio se da vuelta y vuelve boca abajo al mazo de Monstruos.</summary>
    internal void PlayMonsterReturnToDeckLocal(int slotIndex, CardData card)
    {
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        var slot = slots != null && slotIndex >= 0 && slotIndex < slots.Count ? slots[slotIndex] : null;
        if (slot == null) return;
        Sprite front = card != null ? (card.frontSprite != null ? card.frontSprite : (!string.IsNullOrEmpty(card.frontSpritePath) ? Resources.Load<Sprite>(card.frontSpritePath) : null)) : null;
        var obj = slot.GetTopCardObject();
        SpriteRenderer sr = null;
        if (obj != null) { sr = obj.GetComponent<SpriteRenderer>(); if (sr == null) sr = obj.GetComponentInChildren<SpriteRenderer>(); }
        Vector3 center = sr != null ? sr.bounds.center : slot.transform.position;
        float h = sr != null ? sr.bounds.size.y : 0f;
        if (h <= 0.0001f)
        {
            var deck = FindAnyObjectByType<MonsterDeckUI>();
            var dr = deck != null ? deck.deckRenderer : null;
            h = dr != null ? dr.bounds.size.y : 2f;
        }
        int layer = sr != null ? sr.sortingLayerID : 0, order = sr != null ? sr.sortingOrder : 100;
        if (obj != null) foreach (var r in obj.GetComponentsInChildren<Renderer>(false)) if (r != null) r.enabled = false; // la real desaparece: viaja la copia
        CardDealFx.Undeal(center, h, obj != null ? obj.transform.rotation : Quaternion.identity, front, layer, order, DeckType.Monster);
    }

    /// <summary>¿El alma de este monstruo se gana después de su efecto al morir (Rag Man) y no junto con las demás recompensas?</summary>
    internal bool DefersSoulReward(CardData m)
    {
        if (m == null || m.onDeathEffects == null) return false;
        foreach (var fx in m.onDeathEffects)
            if (fx is MonsterDeathActionEffect mda && mda.mode == MonsterDeathActionEffect.Mode.RagManRoll) return true;
        return false;
    }

    private void ReturnMonsterCardToDeckTop(CardData m)
    {
        // Si alguien lo tiene como alma, la pierde (sin ir al descarte)
        foreach (var p in players)
        {
            if (p == null || p.soulCards == null) continue;
            int i = p.soulCards.FindIndex(c => c == m || (c != null && c.cardId == m.cardId));
            if (i < 0) continue;
            var soul = p.soulCards[i];
            p.souls = Mathf.Max(0, p.souls - 1);
            if (!ConsumeExtraSoul(p, soul)) p.soulCards.RemoveAt(i);
            OnSoulStolen?.Invoke(p, soul); // los clientes la quitan igual que un alma robada
            break;
        }
        var disc = GetDiscardPile(CardType.Monster);
        if (disc != null && disc.Remove(m)) RefreshDiscardPileTop(CardType.Monster);
        if (m.sourceScriptableObject != null)
        {
            m.health = m.sourceScriptableObject.health;
            m.roomHealthBonus = 0;
            m.attackDamage = m.sourceScriptableObject.attackDamage;
            m.diceRequirement = m.sourceScriptableObject.diceRequirement;
        }
        var deck = GetDeck(DeckType.Monster);
        if (deck != null && !deck.Contains(m)) deck.Insert(0, m); // cima del mazo de Monstruos = índice 0
    }

    // ---------------------------------------------------------------- Psy Horf

    /// <summary>Psy Horf: el jugador activo recarga cada objeto que controle.</summary>
    internal void RechargeAllItemsOf(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var c in new List<CardData>(p.activeItems))
            if (c != null && !c.isReady && c.cardType != CardType.Soul) RechargeItemCard(p, c);
    }

    // ---------------------------------------------------------------- Ring of Flies

    /// <summary>Ring of Flies: quien tiró el 3 elige a otro jugador (con Loot) y le roba una carta de Loot al azar (obligatorio).</summary>
    internal void BeginStealRandomLootPick(PlayerData thief)
    {
        if (thief == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in PlayersInTurnOrder()) if (o != null && o != thief && o.health > 0 && !IsRoundOneDead(o) && o.hand != null && o.hand.Count > 0) opts.Add(o);
        if (opts.Count == 0) return;
        if (opts.Count == 1) { StealRandomLoot(thief, opts[0]); return; }
        BeginPlayerPick(thief, opts, i =>
        {
            if (i < 0 || i >= opts.Count) i = Random.Range(0, opts.Count); // obligatorio: sin respuesta, al azar
            StealRandomLoot(thief, opts[i]);
        }, KindRingOfFlies);
    }

    // ---------------------------------------------------------------- Pestilence

    /// <summary>Pestilence: el jugador activo causa 'total' de daño dividido como quiera (1 a la vez) entre monstruos y jugadores.</summary>
    internal void BeginActiveSplitDamage(CardData source, int total)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || total <= 0) return;
        var active = GetCurrentPlayer();
        if (active == null) return;
        StartCoroutine(Busy(SplitDamageRoutine(active, source, total)));
    }

    private System.Collections.IEnumerator SplitDamageRoutine(PlayerData active, CardData source, int total)
    {
        var allowed = new HashSet<TargetType> { TargetType.Player, TargetType.Monster };
        for (int i = 0; i < total; i++)
        {
            bool done = false;
            TargetSelection chosen = null;
            RequestTargetFor(active, source, allowed, sel => { chosen = sel; done = true; });
            float deadline = GameClock.Now + GameClock.NoLimit;
            while (!done && GameClock.Now < deadline) yield return null;
            if (chosen == null) yield break; // canceló: el resto del daño se pierde
            ApplyOneDamageToSelection(chosen);
            yield return new WaitForSeconds(0.35f);
        }
    }

    private void ApplyOneDamageToSelection(TargetSelection sel)
    {
        if (sel == null) return;
        if (sel.targetType == TargetType.Player && sel.targetPlayer != null)
        {
            if (sel.targetPlayer.health > 0) ChangePlayerHealth(sel.targetPlayer, -1);
            return;
        }
        if (sel.targetType != TargetType.Monster || sel.targetMonsterCard == null || MonsterSlotManager.Instance == null) return;
        foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
        {
            if (slot == null || !slot.HasMonster() || slot.GetMonsterData() != sel.targetMonsterCard) continue;
            if (!sel.targetMonsterCard.damageShield) slot.PlayTakeDamageAnimation();
            MonsterSlotManager.Instance.DamageMonster(slot, 1);
            return;
        }
    }

    // ---------------------------------------------------------------- Mulliboom

    /// <summary>Mulliboom: el jugador activo causa N de daño a un jugador (puede ser él mismo).</summary>
    internal void BeginActiveDamagesPlayer(int amount)
    {
        var chooser = GetCurrentPlayer();
        if (chooser == null || amount <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o.health > 0 && !IsRoundOneDead(o)) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(chooser, opts, i =>
        {
            if (i < 0 || i >= opts.Count) i = opts.FindIndex(o => o != chooser); // obligatorio: sin respuesta, a otro jugador
            if (i < 0) i = 0;
            if (opts[i].health > 0) ChangePlayerHealth(opts[i], -amount);
        }, KindMulliboom);
    }

    // ---------------------------------------------------------------- Mom's Eye

    /// <summary>Mom's Eye: el jugador activo puede mirar la mano de un jugador.</summary>
    internal void BeginActiveViewsHand()
    {
        var viewer = GetCurrentPlayer();
        if (viewer == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in PlayersInTurnOrder()) if (o != null && o != viewer && o.health > 0 && !IsRoundOneDead(o) && o.hand != null && o.hand.Count > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(viewer, opts, i =>
        {
            if (i < 0 || i >= opts.Count || opts[i].health <= 0) return; // "puede": no mirar
            ViewNextHand(viewer, new List<PlayerData> { opts[i] }, 0, null, 100);
        }, KindMomsEye);
    }

    // ---------------------------------------------------------------- Mom's Dead Hand

    /// <summary>Mom's Dead Hand: el jugador activo puede robar un objeto no eterno que controle otro jugador.</summary>
    internal void BeginActiveStealsItem()
    {
        var owner = GetCurrentPlayer();
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = PayToPlayOptions(owner);
        if (opts.Count == 0) return;
        BeginItemPick(owner, opts, idx =>
        {
            if (idx < 0 || idx >= opts.Count) return;
            var kv = opts[idx];
            if (kv.Key.health <= 0) return; // murió mientras elegía
            if (!kv.Key.activeItems.Contains(kv.Value) && !kv.Key.passiveItems.Contains(kv.Value)) return;
            TransferItem(kv.Key, owner, kv.Value);
        }, KindDeadHandSteal);
    }

    // ---------------------------------------------------------------- Peep

    internal bool MonsterDeckHas(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var deck = GetDeck(DeckType.Monster);
        return deck != null && deck.Exists(c => c != null && string.Equals(c.cardName, name, System.StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Espacios activos que no están siendo atacados; 'emptyOnly': solo los vacíos.</summary>
    private List<int> PeepSlots(bool emptyOnly)
    {
        var list = new List<int>();
        var mgr = MonsterSlotManager.Instance;
        var all = mgr != null ? mgr.GetAllSlots() : null;
        if (all == null) return list;
        for (int i = 0; i < all.Count && i < 30; i++)
        {
            if (all[i] == null || !mgr.IsSlotActive(i)) continue;
            // el espacio del combate solo cuenta como "atacado" si sigue teniendo monstruo: al matar a Peep su espacio queda vacío
            // (el combate termina después de resolver su efecto) y es justo ahí donde va The Bloat
            if (isInCombat && all[i] == combatSlot && all[i].HasMonster()) continue;
            if (emptyOnly && all[i].HasMonster()) continue;
            list.Add(i);
        }
        return list;
    }

    private void PlaceSearchedMonster(string name, int si)
    {
        var mgr = MonsterSlotManager.Instance;
        var all = mgr != null ? mgr.GetAllSlots() : null;
        var d = GetDeck(DeckType.Monster);
        int k = d.FindIndex(c => c != null && string.Equals(c.cardName, name, System.StringComparison.OrdinalIgnoreCase));
        if (all != null && si >= 0 && si < all.Count && all[si] != null && k >= 0)
        {
            var card = d[k];
            d.RemoveAt(k);
            mgr.PlaceOverlayMonster(all[si], card); // en un espacio vacío queda sola; si no, encima del monstruo que haya
        }
        ShuffleDeck(d);
    }

    /// <summary>Peep: busca en el mazo de Monstruos la carta 'name' y el jugador activo la pone en un espacio que no esté siendo atacado; después se mezcla el mazo.</summary>
    internal void BeginSearchMonsterToSlot(string name)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || string.IsNullOrEmpty(name)) return;
        if (!MonsterDeckHas(name)) return;
        // El espacio del monstruo que murió (Peep) todavía lo muestra mientras se resuelve su efecto: ese espacio es el que
        // queda vacío, así que la carta va ahí en cuanto se libere (antes caía encima de otro monstruo)
        var mgr0 = MonsterSlotManager.Instance;
        if (mgr0 != null)
            foreach (var s in mgr0.GetAllSlots())
            {
                if (s == null || s.IsSpecialSlot || !s.HasMonster() || s.HasOverlay() || !IsMonsterDying(s.CurrentMonster)) continue;
                StartCoroutine(PlaceSearchedWhenFreed(name, s, s.CurrentMonster));
                return;
            }
        BeginSearchMonsterToSlotNow(name);
    }

    private System.Collections.IEnumerator PlaceSearchedWhenFreed(string name, MonsterSlot slot, CardData dying)
    {
        float w = 0f;
        while (w < 30f && slot != null && slot.HasMonster() && slot.CurrentMonster == dying) { w += GameClock.DeltaTime; yield return null; }
        if (!MonsterDeckHas(name)) yield break;
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        int si = all != null && slot != null ? all.IndexOf(slot) : -1;
        if (si >= 0 && !slot.HasMonster()) { PlaceSearchedMonster(name, si); NotifyMonsterSlotContentChanged(slot); yield break; }
        BeginSearchMonsterToSlotNow(name);
    }

    private void BeginSearchMonsterToSlotNow(string name)
    {
        if (!MonsterDeckHas(name)) return;
        var chooser = GetCurrentPlayer();
        // Hay un espacio vacío: va ahí sin preguntar
        var empty = PeepSlots(true);
        if (empty.Count > 0) { PlaceSearchedMonster(name, empty[0]); return; }
        var valid = PeepSlots(false);
        if (chooser == null || valid.Count == 0) { ShuffleDeck(GetDeck(DeckType.Monster)); return; }
        if (valid.Count == 1) { PlaceSearchedMonster(name, valid[0]); return; }
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(chooser, ChoiceSetPeep, mask, si =>
        {
            var now = PeepSlots(false);
            if (now.Count == 0) { ShuffleDeck(GetDeck(DeckType.Monster)); return; }
            if (!now.Contains(si)) si = now[0]; // obligatorio: sin respuesta, el primero válido
            PlaceSearchedMonster(name, si);
        });
    }
}
