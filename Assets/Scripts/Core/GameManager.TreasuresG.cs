using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

/// <summary>Tesoros del lote G: Monstro's Tooth, Monster Manual, Mom's Shovel, Mom's Purse/Coin Purse, Mom's Razor, Mom's Box, Mom's Bra, Modeling Clay.</summary>
public partial class GameManager
{
    internal const int KindMonstrosTooth = 39; // Monstro's Tooth: objeto propio a destruir (tablero, obligatorio)
    internal const int KindShovelPlayer = 40;  // Mom's Shovel: jugador al que se le roba un alma
    internal const int KindShovelSoul = 41;    // Mom's Shovel: alma a robar (panel)
    internal const int KindMomsRazor = 42;     // Mom's Razor: ¿causar 1 de daño a quien tiró un 6?
    internal const int KindMomsBox = 43;       // Mom's Box: ¿lootear 1 y descartar 1?
    internal const int KindModelingClay = 44;  // Modeling Clay: objeto a copiar (tablero)
    internal const int ChoiceSetMonsterManual = 17;

    /// <summary>Servidor: Monster Manual marcó (o desmarcó, null) el monstruo que el jugador activo debe atacar. El bridge lo replica.</summary>
    public event System.Action<CardData> OnForcedAttackChanged;

    // ---------------------------------------------------------------- Monstro's Tooth

    internal bool HasMonstrosToothTarget(PlayerData owner)
    {
        if (players == null) return false;
        foreach (var p in players)
        {
            if (p == null || p == owner) continue;
            var t = MonstrosToothTargets(p);
            if (t.Count > 0)
            {
                Debug.Log($"[Monstro's Tooth][DIAG] {p.playerName} tiene objetivo(s): {string.Join(", ", t.ConvertAll(c => $"{c.cardName}(id {c.cardId}, tipo {c.cardType}, eterno {c.isEternal})"))}");
                return true;
            }
        }
        return false;
    }

    /// <summary>Objetos que 'p' puede destruir por Monstro's Tooth: tesoros y trinkets no eternos (nunca personaje, almas, habitaciones ni maldiciones).</summary>
    private List<CardData> MonstrosToothTargets(PlayerData p) =>
        GetDonatableItems(p, null).FindAll(c => c != null && !c.isEternal && !c.hiddenCurse && !IsCurse(c)
            && (c.cardType == CardType.Treasure || c.cardType == CardType.Loot));

    /// <summary>Monstro's Tooth: al inicio del turno del dueño, un jugador al azar destruye un objeto no eterno que controle.</summary>
    internal void BeginMonstrosTooth(PlayerData owner, CardData tooth)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || players == null) return;
        var all = new List<PlayerData>();
        foreach (var p in players) if (p != null && p != owner) all.Add(p); // solo los otros jugadores (nunca el dueño)
        if (all.Count == 0) return;
        var victim = all[Random.Range(0, all.Count)];
        var own = MonstrosToothTargets(victim);
        if (own.Count == 0) return; // no tiene objetos que destruir
        if (own.Count == 1) { DiscardOwnedItem(victim, own[0]); return; }
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var c in own) opts.Add(new KeyValuePair<PlayerData, CardData>(victim, c));
        BeginItemPick(victim, opts, idx =>
        {
            var kv = idx >= 0 && idx < opts.Count ? opts[idx] : opts[Random.Range(0, opts.Count)]; // obligatorio: sin respuesta, uno al azar
            DiscardOwnedItem(kv.Key, kv.Value);
        }, KindMonstrosTooth);
    }

    // ---------------------------------------------------------------- Monster Manual

    private CardData _forcedAttackMonster;
    private GameObject _forcedAttackMarker;
    private Coroutine _forcedAttackWatch;

    internal bool HasMonsterManualTarget() => MonsterManualSlots().Count > 0;

    private List<int> MonsterManualSlots()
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

    /// <summary>Monster Manual: elige un monstruo; el jugador activo debe atacarlo este turno si puede.</summary>
    internal void BeginMonsterManual(PlayerData player)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || player == null) return;
        var valid = MonsterManualSlots();
        if (valid.Count == 0) return;
        System.Action<int> mark = si =>
        {
            var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            if (all == null || si < 0 || si >= all.Count || all[si] == null || !all[si].HasMonster()) return;
            SetForcedAttack(all[si].GetMonsterData());
        };
        if (valid.Count == 1) { mark(valid[0]); return; }
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(player, ChoiceSetMonsterManual, mask, idx => { if (valid.Contains(idx)) mark(idx); });
    }

    private CardData _forcedAttackAlt; // Boss Rush!: el otro monstruo que también cumple la obligación

    private void SetForcedAttack(CardData monster, CardData alt = null)
    {
        _forcedAttackMonster = monster;
        _forcedAttackAlt = alt;
        ShowForcedAttackMarker();
        OnForcedAttackChanged?.Invoke(monster);
        if (_forcedAttackWatch != null) StopCoroutine(_forcedAttackWatch);
        _forcedAttackWatch = monster != null ? StartCoroutine(ForcedAttackWatchRoutine()) : null;
    }

    /// <summary>Fin del turno / ya se atacó / el monstruo dejó la mesa: se quita la obligación.</summary>
    internal void ClearForcedAttack()
    {
        if (_forcedAttackMonster == null && _forcedAttackMarker == null) return;
        bool notify = _forcedAttackMonster != null;
        _forcedAttackMonster = null;
        _forcedAttackAlt = null;
        HideForcedAttackMarker();
        if (_forcedAttackWatch != null) { StopCoroutine(_forcedAttackWatch); _forcedAttackWatch = null; }
        if (notify && !NetworkPrototypeHelper.IsRemoteClient) OnForcedAttackChanged?.Invoke(null);
    }

    private IEnumerator ForcedAttackWatchRoutine()
    {
        while (_forcedAttackMonster != null)
        {
            yield return new WaitForSeconds(0.3f);
            if (_forcedAttackMonster != null && ForcedAttackSlot() == null) { _forcedAttackWatch = null; ClearForcedAttack(); yield break; }
        }
        _forcedAttackWatch = null;
    }

    private MonsterSlot ForcedAttackSlot()
    {
        if (_forcedAttackMonster == null || MonsterSlotManager.Instance == null) return null;
        foreach (var s in MonsterSlotManager.Instance.GetAllSlots())
            if (s != null && s.HasMonster() && s.GetMonsterData() == _forcedAttackMonster) return s;
        return ForcedAltSlot();
    }

    private MonsterSlot ForcedAltSlot()
    {
        if (_forcedAttackAlt == null || MonsterSlotManager.Instance == null) return null;
        foreach (var s in MonsterSlotManager.Instance.GetAllSlots())
            if (s != null && s.HasMonster() && s.GetMonsterData() == _forcedAttackAlt) return s;
        return null;
    }

    internal bool IsForcedAttackMonster(CardData m) => m != null && (m == _forcedAttackMonster || m == _forcedAttackAlt);

    /// <summary>¿'p' está obligado (Monster Manual) a atacar a otro monstruo antes de hacer otra cosa con sus ataques?</summary>
    internal bool ForcedAttackBlocks(PlayerData p)
    {
        if (_forcedAttackMonster == null || p == null || players == null || players.Count == 0) return false;
        if (players[currentPlayerIndex] != p || p.health <= 0) return false;
        if (GetRemainingFreeAttacks(p) <= 0) return false; // "si es posible"
        return ForcedAttackSlot() != null;
    }

    internal bool ForcedAttackBlocksSlot(PlayerData p, MonsterSlot slot) => ForcedAttackBlocks(p) && (slot == null || !IsForcedAttackMonster(slot.GetMonsterData()));

    internal string ForcedAttackHint => _forcedAttackMonster == null ? ""
        : _forcedAttackAlt != null ? $"Boss Rush!: debes atacar a {_forcedAttackMonster.cardName} o a {_forcedAttackAlt.cardName} este turno"
        : _forcedAttackMonster.mustBeAttackedEachTurn ? $"Krampus: debes atacarlo una vez este turno antes de pasar o atacar otra cosa"
        : $"Monster Manual: debes atacar a {_forcedAttackMonster.cardName} este turno";

    private void ShowForcedAttackMarker()
    {
        HideForcedAttackMarker();
        var slot = ForcedAttackSlot();
        if (slot == null) return;
        var obj = slot.GetMonsterObject();
        if (obj == null) return;
        var sr = obj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = obj.GetComponentInChildren<SpriteRenderer>();
        if (sr == null) return;
        _forcedAttackMarker = BuildAngerMarker(sr, obj.transform); // el mismo icono que al atacar a un monstruo
        if (_forcedAttackMarker != null) _forcedAttackMarker.name = "MonsterManualMarker";
    }

    private void HideForcedAttackMarker()
    {
        if (_forcedAttackMarker == null) return;
        _forcedAttackMarker.transform.DOKill();
        Destroy(_forcedAttackMarker);
        _forcedAttackMarker = null;
    }

    /// <summary>Clientes: el servidor marcó (slotIndex) o desmarcó (-1) el monstruo de Monster Manual.</summary>
    internal void Network_MirrorForcedAttack(int slotIndex)
    {
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slotIndex < 0 || all == null || slotIndex >= all.Count || all[slotIndex] == null || !all[slotIndex].HasMonster())
        {
            _forcedAttackMonster = null;
            HideForcedAttackMarker();
            return;
        }
        _forcedAttackMonster = all[slotIndex].GetMonsterData();
        ShowForcedAttackMarker();
    }

    internal int ForcedAttackSlotIndex(CardData monster)
    {
        if (monster == null || MonsterSlotManager.Instance == null) return -1;
        var all = MonsterSlotManager.Instance.GetAllSlots();
        for (int i = 0; i < all.Count; i++) if (all[i] != null && all[i].HasMonster() && all[i].GetMonsterData() == monster) return i;
        return -1;
    }

    // ---------------------------------------------------------------- Mom's Shovel

    private List<PlayerData> ShovelVictims(PlayerData owner)
    {
        var list = new List<PlayerData>();
        if (players == null) return list;
        foreach (var o in players) if (o != null && o != owner && o.souls > 0) list.Add(o);
        return list;
    }

    internal bool HasShovelTarget(PlayerData owner) => ShovelVictims(owner).Count > 0;

    /// <summary>Mom's Shovel: destruye esto; si lo haces, roba un alma de otro jugador.</summary>
    internal void BeginMomsShovel(PlayerData owner, CardData shovel)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        if (shovel != null)
        {
            if (!owner.activeItems.Contains(shovel) && !owner.passiveItems.Contains(shovel)) return; // ya no la tiene: no hay efecto
            DiscardOwnedItem(owner, shovel);
        }
        var victims = ShovelVictims(owner);
        if (victims.Count == 0) return;
        if (victims.Count == 1) { ShovelPickSoul(owner, victims[0]); return; }
        BeginPlayerPick(owner, victims, i =>
        {
            var v = i >= 0 && i < victims.Count ? victims[i] : victims[Random.Range(0, victims.Count)];
            ShovelPickSoul(owner, v);
        }, KindShovelPlayer);
    }

    private void ShovelPickSoul(PlayerData owner, PlayerData victim)
    {
        if (victim == null || victim.souls <= 0) return;
        var cards = new List<CardData>();
        foreach (var c in victim.soulCards) if (c != null) cards.Add(c);
        if (cards.Count <= 1) { StealSoul(owner, victim, cards.Count == 1 ? cards[0] : null); return; }
        BeginCardPick(owner, cards, i =>
        {
            var c = i >= 0 && i < cards.Count ? cards[i] : cards[Random.Range(0, cards.Count)];
            StealSoul(owner, victim, c);
        }, KindShovelSoul);
    }

    private void StealSoul(PlayerData thief, PlayerData victim, CardData soul)
    {
        if (thief == null || victim == null || victim.souls <= 0) return;
        if (SoulGainBlocked) { ShowLocalHint("All Hallows' Eve: los jugadores no pueden ganar almas"); return; } // no se quita: nadie podría ganarla
        if (soul != null && !victim.soulCards.Contains(soul)) return;
        // Un monstruo-alma no debe ir al descarte al quitarse: se quita de la lista sin pasar por ApplySoulLoss
        victim.souls = Mathf.Max(0, victim.souls - 1);
        bool keepsCard = soul != null && ConsumeExtraSoul(victim, soul); // Mom!: la carta le sigue dando almas
        if (soul != null && !keepsCard) victim.soulCards.Remove(soul);
        var item = soul != null && !keepsCard ? (victim.activeItems.Find(c => c != null && c.cardId == soul.cardId && c.cardType == CardType.Soul)
                   ?? victim.passiveItems.Find(c => c != null && c.cardId == soul.cardId && c.cardType == CardType.Soul)) : null;
        if (item != null)
        {
            if (!victim.activeItems.Remove(item)) victim.passiveItems.Remove(item);
            RefreshBoardItems(victim);
            OnItemsChanged?.Invoke(victim);
        }
        OnSoulStolen?.Invoke(victim, soul);
        AddSouls(thief, 1, soul);
    }

    /// <summary>Servidor: a 'victim' le robaron un alma (sin descartarla). El bridge lo replica.</summary>
    public event System.Action<PlayerData, CardData> OnSoulStolen;

    internal void Network_MirrorSoulStolen(PlayerData victim, CardData soul)
    {
        if (victim == null) return;
        victim.souls = Mathf.Max(0, victim.souls - 1);
        if (soul != null && !ConsumeExtraSoul(victim, soul))
        {
            int i = victim.soulCards.FindIndex(c => c != null && c.cardId == soul.cardId);
            if (i >= 0) victim.soulCards.RemoveAt(i);
            var item = victim.activeItems.Find(c => c != null && c.cardId == soul.cardId && c.cardType == CardType.Soul)
                       ?? victim.passiveItems.Find(c => c != null && c.cardId == soul.cardId && c.cardType == CardType.Soul);
            if (item != null)
            {
                if (!victim.activeItems.Remove(item)) victim.passiveItems.Remove(item);
                RefreshBoardItems(victim);
                OnItemsChanged?.Invoke(victim);
            }
        }
        OnSoulLost?.Invoke(victim, soul);
    }

    // ---------------------------------------------------------------- Mom's Purse / Mom's Coin Purse

    /// <summary>Looteos extra del paso de looteo (Mom's Purse, Mom's Coin Purse).</summary>
    internal int ExtraLootStepDraws(PlayerData p)
    {
        if (p == null) return 0;
        int n = 0;
        foreach (var c in p.passiveItems) if (c != null && c.extraLootStep > 0) n += c.extraLootStep;
        foreach (var c in p.activeItems) if (c != null && c.extraLootStep > 0) n += c.extraLootStep;
        if (currentRoom != null && currentRoom.roomPassive == RoomPassive.ExtraLootStep && p == GetCurrentPlayer()) n++; // Blessing of Gluttony
        return n;
    }

    private IEnumerator ExtraLootStepRoutine(PlayerData p, int extra)
    {
        yield return new WaitForSeconds(0.7f); // que llegue primero la carta normal del paso de looteo
        // Cada objeto se anuncia (preview) y da su carta por separado: si no, el segundo aviso tapaba al primero
        var sources = new List<CardData>();
        foreach (var c in p.passiveItems) if (c != null && c.extraLootStep > 0) sources.Add(c);
        foreach (var c in p.activeItems) if (c != null && c.extraLootStep > 0) sources.Add(c);
        foreach (var c in sources)
        {
            OnPassiveItemTriggered?.Invoke(p, c);
            GiveLootCards(p, c.extraLootStep);
            yield return new WaitForSeconds(1.4f);
        }
        // Blessing of Gluttony (habitación): +1 en el paso de looteo del jugador activo
        if (currentRoom != null && currentRoom.roomPassive == RoomPassive.ExtraLootStep && p == GetCurrentPlayer())
        {
            OnPassiveItemTriggered?.Invoke(p, currentRoom);
            GiveLootCards(p, 1);
        }
    }

    // ---------------------------------------------------------------- Mom's Razor

    /// <summary>Mom's Razor: alguien tiró un 6; el dueño puede causarle 1 de daño.</summary>
    internal void BeginMomsRazor(PlayerData owner, CardData razor)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || razor == null) return;
        var victim = CurrentTrigger != null ? CurrentTrigger.roller : null;
        if (victim == null || victim.health <= 0) return;
        BeginCardDecision(owner, razor, yes => { if (yes && victim.health > 0) ChangePlayerHealth(victim, -1); }, KindMomsRazor);
    }

    // ---------------------------------------------------------------- Mom's Box

    /// <summary>Mom's Box: alguien tiró un 4; el dueño puede lootear 1 y luego descartar una carta de Loot.</summary>
    internal void BeginMomsBox(PlayerData owner, CardData box)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || box == null) return;
        BeginCardDecision(owner, box, yes => { if (yes) StartCoroutine(Busy(MomsBoxRoutine(owner))); }, KindMomsBox);
    }

    private IEnumerator MomsBoxRoutine(PlayerData player)
    {
        GiveLootCards(player, 1);
        yield return new WaitForSeconds(0.9f); // que llegue la carta recién looteada al abanico
        if (LootInHand(player).Count == 0) yield break;
        CardData c = null;
        yield return PickHandCardRoutine(player, 2, x => c = x);
        if (c == null || !player.hand.Contains(c)) { var l = LootInHand(player); c = l.Count > 0 ? l[l.Count - 1] : null; } // obligatorio: sin respuesta, la última
        if (c == null || !player.hand.Contains(c)) yield break;
        Vector3? startPos = TryGetPlayerHandWorldPosition(player);
        int handIndex = player.hand.IndexOf(c);
        DiscardCard(player, c);
        OnDeathPenaltyLootDiscarded?.Invoke(player, c, handIndex);
        if (!IsLocalPlayer(player))
        {
            if (startPos.HasValue) AnimateItemToDiscard(c, player, startPos.Value, 0.2f);
            else ResumeDiscardVisuals(c.cardType, refreshNow: true);
        }
        yield return new WaitForSeconds(slideDuration + 0.3f);
    }

    // ---------------------------------------------------------------- Mom's Bra

    /// <summary>Mom's Bra: la próxima instancia de daño que reciba el jugador/monstruo elegido se reduce a 1.</summary>
    internal void ApplyMomsBra(TargetSelection target)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || target == null) return;
        if (target.targetType == TargetType.Player && target.targetPlayer != null)
        {
            target.targetPlayer.damageReduceTo1 = true;
            OnPlayerLootStateChanged?.Invoke(target.targetPlayer);
        }
        else if (target.targetType == TargetType.Monster && target.targetMonsterCard != null)
        {
            target.targetMonsterCard.damageReduceTo1 = true;
        }
    }

    // ---------------------------------------------------------------- Modeling Clay

    private List<KeyValuePair<PlayerData, CardData>> ClayOptions(CardData self)
    {
        var opts = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return opts;
        foreach (var o in players)
        {
            if (o == null) continue;
            foreach (var c in GetDonatableItems(o, self))
                if (!IsCurse(c) && !c.hiddenCurse && c.copyOriginal == null && c.cardName != "Modeling Clay") opts.Add(new KeyValuePair<PlayerData, CardData>(o, c));
        }
        return opts;
    }

    /// <summary>Objetos de la tienda que Modeling Clay puede copiar (índices de slot).</summary>
    private List<int> ClayShopOptions()
    {
        var list = new List<int>();
        if (shopRevealed == null) return list;
        for (int s = 0; s < shopRevealed.Count; s++)
        {
            var c = shopRevealed[s];
            if (c != null && !c.isEternal && !c.hiddenCurse && !IsCurse(c) && c.cardName != "Modeling Clay") list.Add(s);
        }
        return list;
    }

    internal bool HasClayTarget(CardData self) => ClayOptions(self).Count > 0 || ClayShopOptions().Count > 0;

    /// <summary>Modeling Clay: elige un objeto no eterno; esto se vuelve una copia de ese objeto (para siempre).</summary>
    internal void BeginModelingClay(PlayerData owner, CardData clay)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || clay == null) return;
        var opts = ClayOptions(clay);
        var shopSlots = ClayShopOptions(); // "un objeto": también los de la tienda
        int total = opts.Count + shopSlots.Count;
        if (total == 0) return;
        var first = opts.Count > 0 ? opts[0].Value : shopRevealed[shopSlots[0]];
        System.Action<int> onPick = idx =>
        {
            if (idx < 0 || idx >= total) return;
            var src = idx < opts.Count ? opts[idx].Value : shopRevealed[shopSlots[idx - opts.Count]];
            if (src == null || (!owner.activeItems.Contains(clay) && !owner.passiveItems.Contains(clay))) return;
            MakeClayCopy(owner, clay, src);
        };
        _cardDecision = new CardDecision { player = owner, card = first, itemOptions = opts, shopSlotOptions = shopSlots, onPick = onPick, kind = KindModelingClay, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, first, true);
        ShowCardDecisionLocal(owner, first, KindModelingClay, null, null, opts, CardDecisionOptionIds);
    }

    private void MakeClayCopy(PlayerData owner, CardData item, CardData src)
    {
        ApplyClayCopy(owner, item, src);
        OnPassiveItemTriggered?.Invoke(owner, src);
        OnItemCopyChanged?.Invoke(owner, item, src);
    }

    /// <summary>Servidor y clientes: 'item' pasa a ser copia permanente de 'src' (y cambia de lista activa/pasiva si hace falta).</summary>
    private void ApplyClayCopy(PlayerData owner, CardData item, CardData src)
    {
        item.BecomeFullCopyOf(src);
        if (item.isPassive) item.isReady = true; // como pasivo no se ve girado; como activo queda gastado (se acaba de usar)
        if (item.isPassive) { if (owner.activeItems.Remove(item)) owner.passiveItems.Add(item); }
        else { if (owner.passiveItems.Remove(item)) owner.activeItems.Add(item); }
        RefreshBoardItems(owner);
        OnItemsChanged?.Invoke(owner);
    }

    /// <summary>Color con el que se ve en el tablero una copia de Modeling Clay.</summary>
    public static readonly Color ClayTint = new Color(0.86f, 0.6f, 0.48f, 1f);
    public static Color BoardItemColor(CardData c) => c != null && c.IsClayCopy ? ClayTint : Color.white;

    private static Sprite s_clayIcon;
    /// <summary>Icono de Modeling Clay (el bloque de plastilina, sin fondo) para la vista previa de sus copias.</summary>
    private static Sprite s_glitchIcon;
    public static Sprite GlitchIconSprite()
    {
        if (s_glitchIcon == null) s_glitchIcon = Resources.Load<Sprite>("Elementos/icon_glitch");
        return s_glitchIcon;
    }

    public static Sprite ClayIconSprite()
    {
        if (s_clayIcon == null) s_clayIcon = Resources.Load<Sprite>("Elementos/icon_modeling_clay");
        return s_clayIcon;
    }
}
