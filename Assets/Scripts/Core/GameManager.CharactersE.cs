using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Personajes del lote S (Tainted): The Benighted (Hemoptysis), The Deceiver (Ceremonial Blade), The Dauntless (Hypercoagulation),
/// The Curdled (Sumptorium), The Capricious (Glitch; su habilidad también puede descartar un objeto de la tienda), The Broken (Spindown Dice).
/// </summary>
public partial class GameManager
{
    internal const int ChoiceSetSumptorium = 42; // Sumptorium: monstruo que gana -1 al dado (tablero)
    internal const int ChoiceSetHemoAttack = 43; // Hemoptysis: monstruo cuyo ataque se vuelve 1 (tablero)
    internal const int ChoiceSetHemoMulti = 44;  // Hemoptysis: hasta 2 monstruos o jugadores a la vez (tablero, selección múltiple)
    internal const int KindSpindownItem = 92;    // Spindown Dice: objeto no eterno a destruir (tablero: jugadores y tienda)
    internal const int KindSpindownShop = 93;    // Spindown Dice: objeto de la tienda que gana el dueño del destruido (opcional)
    internal const int KindGlitchShop = 94;      // Glitch: objeto de la tienda cuyas habilidades gana
    internal const int KindCapriciousShop = 95;  // The Capricious: objeto de la tienda al descarte

    private int _selfRechargeDepth; // Spindown Dice: su propio "recarga esto" sí lo recarga

    /// <summary>Spindown Dice: ¿se puede recargar por esta vía? Solo su propio efecto lo recarga.</summary>
    internal bool RechargeAllowed(CardData item) => item == null || !item.rechargeOnlyBySelf || _selfRechargeDepth > 0;

    /// <summary>"Recarga esto" del propio objeto (también para Spindown Dice).</summary>
    internal void RechargeSelf(PlayerData player, CardData item)
    {
        _selfRechargeDepth++;
        try { RechargeItemCard(player, item); }
        finally { _selfRechargeDepth--; }
    }

    // ---------------------------------------------------------------- Selección de monstruos

    private List<int> AnyMonsterSlotsForEffects()
    {
        var valid = new List<int>();
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots == null) return valid;
        for (int i = 0; i < slots.Count && i < 16; i++)
        {
            var s = slots[i];
            if (s == null || !s.HasMonster()) continue;
            var m = s.GetMonsterData();
            if (IsMonsterLike(m) && !IsMonsterDying(m)) valid.Add(i);
        }
        return valid;
    }

    private void PickOneMonster(PlayerData chooser, int setId, Action<CardData> apply)
    {
        var valid = AnyMonsterSlotsForEffects();
        if (valid.Count == 0) return;
        Action<int> go = si =>
        {
            var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            if (all == null || si < 0 || si >= all.Count || all[si] == null || !all[si].HasMonster()) return;
            apply(all[si].GetMonsterData());
        };
        if (valid.Count == 1) { go(valid[0]); return; }
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(chooser, setId, mask, idx => go(valid.Contains(idx) ? idx : valid[0])); // obligatorio
    }

    // ---------------------------------------------------------------- Sumptorium

    /// <summary>Sumptorium (remueve 2 contadores): un monstruo gana -1 al dado hasta el final del turno.</summary>
    internal void BeginSumptoriumDice(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        PickOneMonster(owner, ChoiceSetSumptorium, m =>
        {
            ApplyTempDiceBuff(m, -1);
            LogGame($"{LogCard(m)} gana -1 al dado hasta el final del turno ({LogCardName("Sumptorium")})");
        });
    }

    // ---------------------------------------------------------------- Hemoptysis

    /// <summary>Hemoptysis (remueve 1 contador): el ataque de un monstruo se vuelve 1 (hasta el final del turno).</summary>
    internal void BeginHemoptysisAttack(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        PickOneMonster(owner, ChoiceSetHemoAttack, m =>
        {
            int d = 1 - m.attackDamage;
            if (d != 0) ApplyTemporaryAttackBuff(new TargetSelection { targetType = TargetType.Monster, targetMonsterCard = m }, d);
            LogGame($"El ataque de {LogCard(m)} se vuelve 1 ({LogCardName("Hemoptysis")})");
        });
    }

    /// <summary>Hemoptysis (remueve 2 contadores): 1 de daño a hasta 2 monstruos o jugadores, elegidos a la vez en el tablero.</summary>
    internal void BeginHemoptysisDamage(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var valid = AnyMonsterSlotsForEffects();
        if (players != null)
            foreach (var pl in players) if (pl != null && pl.health > 0 && pl.playerId >= 0 && pl.playerId < 15) valid.Add(16 + pl.playerId);
        if (valid.Count == 0) return;
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(owner, ChoiceSetHemoMulti, mask, _ =>
        {
            var answer = TakePickListAnswer() ?? Array.Empty<int>();
            var chosen = new List<int>();
            foreach (var a in answer) if (valid.Contains(a) && !chosen.Contains(a) && chosen.Count < 2) chosen.Add(a);
            foreach (var idx in chosen)
            {
                if (idx < 16)
                {
                    var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                    if (all != null && idx < all.Count && all[idx] != null && all[idx].HasMonster())
                    {
                        if (!all[idx].GetMonsterData().damageShield) all[idx].PlayTakeDamageAnimation();
                        MonsterSlotManager.Instance.DamageMonster(all[idx], 1);
                    }
                }
                else
                {
                    var t = players.Find(pl => pl != null && pl.playerId == idx - 16);
                    if (t != null && t.health > 0) ChangePlayerHealth(t, -1);
                }
            }
        });
    }

    // ---------------------------------------------------------------- Hypercoagulation / Ceremonial Blade

    /// <summary>Final del turno de su dueño: Hypercoagulation con 3+ contadores los remueve todos y lootea 3.</summary>
    private bool PushHypercoagulationEnd(PlayerData owner)
    {
        if (owner == null) return false;
        bool any = false;
        foreach (var it in OwnedItemsSnapshot(owner))
        {
            if (it.maxHealthPerCounter <= 0 || it.counters < 3) continue;
            var item = it;
            PushChainLink(new ChainLink
            {
                kind = ChainLinkKind.Trigger, owner = owner, card = item, label = $"{item.cardName}: remueve sus contadores y lootea 3",
                resolve = () =>
                {
                    if (item.counters < 3) return true;
                    AddCounters(owner, item, -item.counters);
                    LogGame($"{LogName(owner)} remueve los contadores de {LogCard(item)} y lootea 3");
                    GiveLootCards(owner, 3);
                    return true;
                }
            });
            any = true;
        }
        return any;
    }

    /// <summary>Ceremonial Blade: cada vez que su dueño mata a un monstruo, lootea N.</summary>
    private void FireLootOnKill(PlayerData killer)
    {
        if (killer == null || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var it in OwnedItemsSnapshot(killer))
        {
            if (it.lootOnKill <= 0) continue;
            var item = it;
            PushChainLink(new ChainLink
            {
                kind = ChainLinkKind.Trigger, owner = killer, card = item, label = $"{item.cardName}: lootea {item.lootOnKill}",
                resolve = () => { GiveLootCards(killer, item.lootOnKill); return true; }
            });
        }
    }

    private static List<CardData> OwnedItemsSnapshot(PlayerData p)
    {
        var l = new List<CardData>();
        if (p == null) return l;
        foreach (var c in p.passiveItems) if (c != null) l.Add(c);
        foreach (var c in p.activeItems) if (c != null && !l.Contains(c)) l.Add(c);
        return l;
    }

    // ---------------------------------------------------------------- Spindown Dice

    /// <summary>Spindown Dice: destruye un objeto no eterno (de un jugador o de la tienda). Si era de un jugador, ese jugador puede ganar un objeto de la tienda.</summary>
    internal void BeginSpindown(PlayerData owner)
    {
        if (owner == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = AllDestroyableItems();
        var shop = new List<int>();
        for (int s = 0; shopRevealed != null && s < shopRevealed.Count; s++)
            if (shopRevealed[s] != null && !shopRevealed[s].isEternal && !shopRevealed[s].hiddenCurse) shop.Add(s);
        int total = opts.Count + shop.Count;
        if (total == 0) return;
        var first = opts.Count > 0 ? opts[0].Value : shopRevealed[shop[0]];
        Action<int> onPick = idx =>
        {
            if (idx < 0 || idx >= total) idx = UnityEngine.Random.Range(0, total); // obligatorio
            if (idx < opts.Count)
            {
                var kv = opts[idx];
                if (!kv.Key.activeItems.Contains(kv.Value) && !kv.Key.passiveItems.Contains(kv.Value)) return;
                LogGame($"{LogName(owner)} destruye {LogCard(kv.Value)} de {LogName(kv.Key)} ({LogCardName("Spindown Dice")})");
                DiscardOwnedItem(kv.Key, kv.Value);
                BeginSpindownShop(kv.Key);
            }
            else
            {
                int s = shop[idx - opts.Count];
                if (shopRevealed != null && s < shopRevealed.Count && shopRevealed[s] != null)
                {
                    LogGame($"{LogName(owner)} destruye {LogCard(shopRevealed[s])} de la tienda ({LogCardName("Spindown Dice")})");
                    DiscardShopSlot(s);
                }
            }
        };
        _cardDecision = new CardDecision { player = owner, card = first, itemOptions = opts, shopSlotOptions = shop, onPick = onPick, kind = KindSpindownItem, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, first, true);
        ShowCardDecisionLocal(owner, first, KindSpindownItem, null, null, opts, CardDecisionOptionIds);
    }

    private void BeginSpindownShop(PlayerData p)
    {
        if (p == null) return;
        var slots = new List<int>();
        for (int s = 0; shopRevealed != null && s < shopRevealed.Count; s++) if (shopRevealed[s] != null && !shopRevealed[s].hiddenCurse) slots.Add(s);
        if (slots.Count == 0) return;
        var first = shopRevealed[slots[0]];
        Action<int> onPick = i =>
        {
            if (i < 0 || i >= slots.Count) return; // "puede": no quiso
            int s = slots[i];
            if (shopRevealed == null || s >= shopRevealed.Count || shopRevealed[s] == null) return;
            LogGame($"{LogName(p)} gana {LogCard(shopRevealed[s])} de la tienda ({LogCardName("Spindown Dice")})");
            GainShopItemFree(p, s);
        };
        _cardDecision = new CardDecision { player = p, card = first, itemOptions = new List<KeyValuePair<PlayerData, CardData>>(), shopSlotOptions = slots, onPick = onPick, kind = KindSpindownShop, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(p, first, true);
        ShowCardDecisionLocal(p, first, KindSpindownShop, null, null, _cardDecision.itemOptions, CardDecisionOptionIds);
    }

    // ---------------------------------------------------------------- Glitch

    private static CardData GlitchOf(PlayerData p)
    {
        if (p == null) return null;
        return p.passiveItems.Find(c => c != null && c.IsGlitch) ?? p.activeItems.Find(c => c != null && c.IsGlitch);
    }

    /// <summary>Glitch vuelve a ser él mismo (conserva si estaba cargado).</summary>
    private void RevertGlitch(PlayerData owner, CardData item, bool notify = true, bool fx = true)
    {
        if (item == null || !item.IsGlitchCopy) return;
        bool ready = item.isReady;
        item.RevertCopy();
        item.isReady = item.isPassive || ready;
        MoveItemToKindList(owner, item);
        if (fx) PlayGlitchFx(owner, item);
        if (notify && owner != null) OnItemCopyChanged?.Invoke(owner, item, null);
    }

    /// <summary>Glitch: animación de distorsión sobre su carta en el tablero (en todos los procesos).</summary>
    private void PlayGlitchFx(PlayerData owner, CardData item)
    {
        if (owner == null || item == null || !isActiveAndEnabled) return;
        StartCoroutine(GlitchFxNextFrame(owner, item));
    }

    private System.Collections.IEnumerator GlitchFxNextFrame(PlayerData owner, CardData item)
    {
        yield return null; // el tablero ya se refrescó con el sprite nuevo
        SpriteRenderer sr = null;
        var reg = UIRegistry.Instance;
        if (reg != null && reg.TryGetPlayerBoard(owner.playerId, out var board) && board != null && board.eternalItemRenderer != null)
        {
            var pv = board.eternalItemRenderer.GetComponent<PlayerItemPreview>();
            if (pv != null && pv.Card == item) sr = board.eternalItemRenderer;
        }
        if (sr == null)
            foreach (var pv in FindObjectsByType<PlayerItemPreview>(FindObjectsSortMode.None))
                if (pv != null && pv.Card == item) { sr = pv.GetComponent<SpriteRenderer>(); break; }
        if (sr != null) GlitchFx.Play(sr);
    }

    /// <summary>Al morir, Glitch vuelve a ser él mismo.</summary>
    internal void RevertGlitchOnDeath(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var g = GlitchOf(p);
        if (g != null && g.IsGlitchCopy) RevertGlitch(p, g);
    }

    /// <summary>Carta que se ve en la cadena para un efecto de personaje (The Capricious): su carta de personaje.</summary>
    internal CardData CharacterCardFor(PlayerData p)
    {
        if (p == null) return null;
        var so = GetCharacterSO(p.character);
        string name = so != null && !string.IsNullOrEmpty(so.characterName) ? so.characterName : p.character.ToString();
        return new CardData(CharacterCardId, name, CardType.Character, null) { frontSprite = so != null ? so.characterCardFront : null };
    }
    internal const int CharacterCardId = -2; // en la red: "la carta de personaje del dueño del eslabón"

    /// <summary>Glitch gana las habilidades (y el aspecto) de 'src' hasta que se revierta.</summary>
    private void ApplyGlitchCopy(PlayerData owner, CardData item, CardData src, bool notify = true)
    {
        if (item == null || src == null) return;
        if (item.copyOriginal != null) RevertGlitch(owner, item, false, false);
        bool ready = item.isReady;
        item.BecomeFullCopyOf(src);
        item.copyPermanent = false; // temporal (no es Modeling Clay)
        item.isReady = item.isPassive || ready;
        MoveItemToKindList(owner, item);
        PlayGlitchFx(owner, item);
        if (notify && owner != null) { OnPassiveItemTriggered?.Invoke(owner, src); OnItemCopyChanged?.Invoke(owner, item, src); }
    }

    private void MoveItemToKindList(PlayerData owner, CardData item)
    {
        if (owner == null || item == null) return;
        if (item.isPassive) { if (owner.activeItems.Remove(item)) owner.passiveItems.Add(item); }
        else { if (owner.passiveItems.Remove(item)) owner.activeItems.Add(item); }
        RefreshBoardItems(owner);
        OnItemsChanged?.Invoke(owner);
    }

    /// <summary>Clientes: reflejan la copia de Glitch (src) o su fin (null).</summary>
    internal void Network_MirrorGlitchCopy(PlayerData owner, CardData item, CardData src)
    {
        if (src != null) ApplyGlitchCopy(owner, item, src, false);
        else RevertGlitch(owner, item, false);
    }

    /// <summary>Inicio / final del turno de su dueño: Glitch deja la copia anterior y gana las habilidades de un objeto de la tienda (al final, además se recarga).</summary>
    private bool PushGlitchLink(PlayerData owner, bool endOfTurn)
    {
        var g = GlitchOf(owner);
        if (g == null || NetworkPrototypeHelper.IsRemoteClient) return false;
        PushChainLink(new ChainLink
        {
            kind = ChainLinkKind.Trigger, owner = owner, card = g.IsGlitchCopy && g.copyOriginal != null ? g.copyOriginal : g, // en la cadena se ve Glitch, no lo que copia
            label = endOfTurn ? "Glitch: elige un objeto de la tienda (hasta el inicio de tu próximo turno) y se recarga" : "Glitch: elige un objeto de la tienda (hasta el final del turno)",
            resolve = () =>
            {
                if (!owner.passiveItems.Contains(g) && !owner.activeItems.Contains(g)) return true;
                RevertGlitch(owner, g);
                var slots = new List<int>();
                for (int s = 0; shopRevealed != null && s < shopRevealed.Count; s++)
                    if (shopRevealed[s] != null && !shopRevealed[s].hiddenCurse && !IsCurse(shopRevealed[s])) slots.Add(s);
                if (slots.Count == 0) { if (endOfTurn) RechargeItemCard(owner, g); return true; }
                var first = shopRevealed[slots[0]];
                Action<int> onPick = i =>
                {
                    if (i < 0 || i >= slots.Count) i = UnityEngine.Random.Range(0, slots.Count); // obligatorio
                    int s = slots[i];
                    var src = shopRevealed != null && s < shopRevealed.Count ? shopRevealed[s] : null;
                    if (src != null && (owner.passiveItems.Contains(g) || owner.activeItems.Contains(g)))
                    {
                        ApplyGlitchCopy(owner, g, src);
                        LogGame($"{LogName(owner)}: {LogCardName("Glitch")} gana las habilidades de {LogCard(src)}");
                    }
                    if (endOfTurn && !g.isReady) RechargeItemCard(owner, g); // "recarga esto"
                };
                _cardDecision = new CardDecision { player = owner, card = first, itemOptions = new List<KeyValuePair<PlayerData, CardData>>(), shopSlotOptions = slots, onPick = onPick, kind = KindGlitchShop, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
                PauseTurnTimer();
                OnCardDecisionChanged?.Invoke(owner, first, true);
                ShowCardDecisionLocal(owner, first, KindGlitchShop, null, null, _cardDecision.itemOptions, CardDecisionOptionIds);
                return true;
            }
        });
        return true;
    }

    /// <summary>Final del turno: efectos del lote que van por código (Hypercoagulation, Glitch).</summary>
    private bool FireTaintedEndOfTurn(PlayerData ending)
    {
        bool a = PushHypercoagulationEnd(ending);
        bool b = PushGlitchLink(ending, true);
        return a || b;
    }

    // ---------------------------------------------------------------- The Capricious

    /// <summary>The Capricious: su habilidad también puede poner un objeto de la tienda en el descarte (en su turno o respondiendo).</summary>
    public bool CanUseCapriciousDiscard(PlayerData p)
    {
        if (p == null || p.character != CharacterType.TheCapricious || p.health <= 0 || !p.characterAbilityReady) return false;
        if (ChainBlocksPlays || TrinityShieldBlocks(p) || IsCardDecisionOpen || RestockSlots().Count == 0) return false;
        bool myTurn = GetCurrentPlayer() == p && currentPhase == GamePhase.Action;
        return myTurn || Chain.IsWindowOpen;
    }

    /// <summary>Botón de la carta de personaje: en red lo pide al servidor.</summary>
    public void RequestCapriciousDiscard(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) { NetworkGameBridge.Instance?.RequestCapriciousDiscardServerRpc(); return; }
        UseCapriciousDiscard(p);
    }

    internal void UseCapriciousDiscard(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        if (!CanUseCapriciousDiscard(p)) { PlayDeniedFor(p); return; }
        p.characterAbilityReady = false; // el costo se paga al activarla
        OnPlayerLootStateChanged?.Invoke(p);
        LogGame($"{LogName(p)} usa su habilidad: pone un objeto de la tienda en el descarte");
        PushChainLink(new ChainLink
        {
            kind = ChainLinkKind.ItemAbility, owner = p, card = CharacterCardFor(p),
            label = "The Capricious: pon un objeto de la tienda en el descarte",
            resolve = () => { BeginVoidShop(p, KindCapriciousShop); return true; }
        });
    }
}
