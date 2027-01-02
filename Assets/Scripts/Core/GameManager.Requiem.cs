using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Lote de personajes T (Requiem): The Deserter (Anima Sola → The Revenant), The Harlot (Gello), The Fettered (Dead Weight),
/// The Enigma (Flip) y The Empty (Abyss). Dos mecánicas nuevas: cartas que se dan vuelta y objetos que se pueden atacar.
/// </summary>
public partial class GameManager
{
    internal const int KindDeadWeight = 96;      // Dead Weight: monstruo u objeto no eterno a silenciar (tablero)
    internal const int KindAbyss = 97;           // Abyss: objeto propio a destruir (tablero)
    internal const int ChoiceSetGello = 45;      // Gello: otro monstruo que recibe el daño (tablero)
    internal const int ShopCodeMonsterBase = 1000; // Dead Weight: los espacios de monstruo viajan como códigos de "tienda" >= 1000

    /// <summary>Servidor: un objeto se dio vuelta (Anima Sola ↔ The Revenant).</summary>
    public event Action<PlayerData, CardData, bool> OnItemFlipChanged;
    /// <summary>Servidor: Dead Weight silenció algo. kind 0 = objeto (a = jugador), 1 = monstruo (a = espacio de GetAllSlots).</summary>
    public event Action<int, int, int, bool> OnCardSilenced;
    /// <summary>Servidor: un personaje se dio vuelta (Flip: The Enigma ↔ su otro lado). int = CharacterType nuevo.</summary>
    public event Action<PlayerData, int> OnCharacterFlipped;

    /// <summary>Cada frame, en todos los procesos.</summary>
    private void TickRequiem()
    {
        var mgr = MonsterSlotManager.Instance;
        if (mgr != null) mgr.SyncItemSlots(players);
        ReconcileSilenced();
        SilencedIcons.Ensure();
    }

    // ---------------------------------------------------------------- Anima Sola / The Revenant

    private static CardData FlipItemOf(PlayerData p)
    {
        if (p == null) return null;
        return p.activeItems.Find(c => c != null && c.flipSideMonster != null) ?? p.passiveItems.Find(c => c != null && c.flipSideMonster != null);
    }

    /// <summary>Anima Sola: "voltea este objeto" → aparece The Revenant, que cualquier jugador puede atacar en su turno.</summary>
    internal void BeginAnimaSola(PlayerData owner, CardData card)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        var item = card != null && card.flipSideMonster != null && (owner.activeItems.Contains(card) || owner.passiveItems.Contains(card)) ? card : FlipItemOf(owner);
        if (item == null || item.flipped) return;
        SetItemFlipped(owner, item, true);
        LogGame($"{LogName(owner)} voltea {LogCard(item)}: aparece {LogCardName(item.flipSideMonster.cardName)}, que puede ser atacado");
    }

    private void SetItemFlipped(PlayerData owner, CardData item, bool on)
    {
        if (item == null || item.flipped == on) return;
        item.flipped = on;
        OnItemFlipChanged?.Invoke(owner, item, on);
        if (owner != null) OnItemStateChanged?.Invoke(owner, item);
    }

    internal void Network_MirrorItemFlip(PlayerData owner, int cardId, bool on)
    {
        if (owner == null) return;
        var item = owner.activeItems.Find(c => c != null && c.cardId == cardId) ?? owner.passiveItems.Find(c => c != null && c.cardId == cardId);
        if (item != null) item.flipped = on; // el espacio atacable lo crea/quita SyncItemSlots
    }

    private CardData _itemMonsterDying;
    private bool _killIsItemMonster;
    private bool IsItemMonsterDying(CardData m) => m != null && m == _itemMonsterDying;

    /// <summary>
    /// MonsterSlotManager.DefeatMonster (espacio de objeto): The Revenant llegó a 0♥. Quien lo atacaba gana su recompensa, luego la carta
    /// vuelve a su lado (Anima Sola: su dueño lootea 1) y ese jugador puede atacar una vez adicional en este turno.
    /// </summary>
    internal void DefeatItemMonster(MonsterSlot slot, PlayerData killer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || slot == null) return;
        var m = slot.GetMonsterData();
        if (m == null || IsItemMonsterDying(m)) return;
        _itemMonsterDying = m;
        if (killer == null) killer = GetCurrentPlayer();
        LogGame($"{LogName(killer)} derrota a {LogCard(m)}");
        if (killer != null)
        {
            int mult = Mathf.Max(1, GetMonsterRewardMultiplier());
            if (m.rewardCoins > 0) ChangePlayerCoinsFromMonster(killer, m.rewardCoins * mult, slot);
            if (m.rewardLootCards > 0) GiveLootCards(killer, m.rewardLootCards * mult);
            if (m.rewardTreasure > 0) GrantTreasuresStaggered(killer, m.rewardTreasure * mult);
        }
        slot.PlayTakeDamageAnimation(); // el golpe que lo mata también se ve (no sale volando del espacio como los demás)
        OnAnyMonsterDied(m);
        _killIsItemMonster = true; // matar a The Revenant no deja cambiar de habitación
        try { OnMonsterKilled(killer); } // "cada vez que matas a un monstruo" (Ceremonial Blade, Book of Virtues...)
        finally { _killIsItemMonster = false; }
        StartCoroutine(ItemMonsterKilledRoutine(slot.ItemOwner, slot.ItemCard, slot, m, killer));
    }

    private IEnumerator ItemMonsterKilledRoutine(PlayerData owner, CardData item, MonsterSlot slot, CardData m, PlayerData killer)
    {
        float waited = 0f;
        while (isInCombat && combatSlot == slot && waited < 15f) { waited += GameClock.DeltaTime; yield return null; } // que el combate lo vea muerto y termine
        RunWhenChainIdle(() =>
        {
            if (_itemMonsterDying == m) _itemMonsterDying = null;
            if (owner != null && item != null && item.flipped)
            {
                SetItemFlipped(owner, item, false);
                LogGame($"{LogCard(item)} vuelve a su lado: {LogName(owner)} lootea 1");
                GiveLootCards(owner, 1); // "cuando esto es volteado a este lado, lootea 1"
            }
            if (killer != null && killer.health > 0 && killer == GetCurrentPlayer()) GrantExtraAttack(killer, 1);
        });
    }

    // ---------------------------------------------------------------- Gello

    internal bool GelloCanUse() => isInCombat && combatSlot != null && combatSlot.HasMonster() && !IsMonsterDying(combatSlot.CurrentMonster);

    /// <summary>
    /// Gello: el monstruo que está siendo atacado se cura a su vida máxima; otro monstruo recibe tanto daño como vida se curó.
    /// Si no es el turno de quien lo usa, se cancela el ataque y el jugador activo puede atacar una vez adicional.
    /// </summary>
    internal void BeginGello(PlayerData owner)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null || MonsterSlotManager.Instance == null || !GelloCanUse()) return;
        var slot = combatSlot;
        var m = slot.CurrentMonster;
        int healed = Mathf.Max(0, MonsterMaxHealth(m) - m.health);
        if (healed > 0)
        {
            MonsterSlotManager.Instance.HealMonster(slot, healed);
            slot.PlayHealAnimation();
        }
        LogGame($"{LogName(owner)} cura a {LogCard(m)} en {healed} ({LogCardName("Gello")})");
        bool notMyTurn = owner != GetCurrentPlayer();
        Action after = () =>
        {
            if (!notMyTurn || !HasAttackToCancel()) return;
            LogGame($"Se cancela el ataque de {LogName(GetCurrentPlayer())}; puede atacar una vez adicional ({LogCardName("Gello")})");
            CancelWholeAttack(true);
        };
        if (healed <= 0) { after(); return; }
        var all = MonsterSlotManager.Instance.GetAllSlots();
        var valid = new List<int>();
        for (int i = 0; i < all.Count && i < 16; i++)
        {
            var s = all[i];
            if (s == null || s == slot || !s.HasMonster()) continue;
            var mm = s.GetMonsterData();
            if (IsMonsterLike(mm) && !IsMonsterDying(mm)) valid.Add(i);
        }
        if (valid.Count == 0) { after(); return; }
        int dmg = healed;
        Action<int> hit = si =>
        {
            var a2 = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            if (a2 != null && si >= 0 && si < a2.Count && a2[si] != null && a2[si].HasMonster())
            {
                LogGame($"{LogCardName("Gello")} causa {dmg} de daño a {LogCard(a2[si].GetMonsterData())}");
                MonsterSlotManager.Instance.DamageMonster(a2[si], dmg);
            }
            after();
        };
        if (valid.Count == 1) { hit(valid[0]); return; }
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        mask |= Mathf.Clamp(dmg, 0, 63) << 20; // bits 20+: el daño que se causará (se muestra en el aviso, también en los clientes)
        BeginChoice(owner, ChoiceSetGello, mask, idx => hit(valid.Contains(idx) ? idx : valid[Random.Range(0, valid.Count)]));
    }

    // ---------------------------------------------------------------- Flip (The Enigma)

    private static CardData FlipEternalOf(PlayerData p)
    {
        if (p == null) return null;
        foreach (var list in new[] { p.passiveItems, p.activeItems })
            foreach (var c in list) if (c != null && !c.silenced && c.cardName == "Flip") return c;
        return null;
    }

    /// <summary>Flip: tras pagar las penalizaciones de muerte, voltea el personaje (si puede), lo recarga, descarta la mano y lootea 3.</summary>
    private IEnumerator FlipAfterDeathRoutine(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient || FlipEternalOf(p) == null) yield break;
        var so = GetCharacterSO(p.character);
        if (so != null && so.flipSideCharacter != null)
        {
            FlipCharacter(p, so.flipSideCharacter);
            LogGame($"{LogName(p)} voltea su personaje: ahora es {LogCardName(so.flipSideCharacter.characterName)} ({LogCardName("Flip")})");
        }
        RechargeCharacter(p);
        LogGame($"{LogName(p)} descarta su mano y lootea 3 ({LogCardName("Flip")})");
        // Se espera a que termine de descartar y de lootear las 3 (el turno no pasa mientras tanto: sigue la pena de muerte en curso)
        yield return StartCoroutine(DiscardThenDealRoutine(new List<PlayerData> { p }, 3));
        yield return new WaitForSeconds(0.4f);
    }

    internal void FlipCharacter(PlayerData p, CharacterDataSO to)
    {
        if (p == null || to == null) return;
        ApplyCharacterFlipLocal(p, to);
        OnCharacterFlipped?.Invoke(p, (int)to.characterType);
    }

    /// <summary>Todos los procesos: cambia el personaje por su otro lado (vida máxima y ataque según la diferencia impresa) y redibuja su carta.</summary>
    internal void ApplyCharacterFlipLocal(PlayerData p, CharacterDataSO to)
    {
        if (p == null || to == null || p.character == to.characterType) return;
        var from = GetCharacterSO(p.character);
        int dHp = from != null ? to.startingHealth - from.startingHealth : 0;
        int dAtk = from != null ? to.startingAttack - from.startingAttack : 0;
        p.character = to.characterType;
        p.maxHealth = Mathf.Max(1, p.maxHealth + dHp); // la vida máxima no viaja por red: cada proceso la ajusta
        if (!NetworkPrototypeHelper.IsRemoteClient) // vida y ataque actuales: los manda el servidor (en un cliente se sumaría dos veces)
        {
            if (p.health > p.maxHealth) { p.health = p.maxHealth; MaxHealthClampFrame = Time.frameCount; }
            p.attackDamage = Mathf.Max(0, p.attackDamage + dAtk);
        }
        OnPlayerHealthChanged?.Invoke(p, p.health);
        OnPlayerAttackChanged?.Invoke(p, p.attackDamage);
        foreach (var d in FindObjectsByType<PlayerBoardDisplay>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (d != null && d.BoundPlayer == p) d.PlayCharacterFlip(p, to); // la carta gira y muestra su otro lado
    }

    internal void Network_MirrorCharacterFlip(PlayerData p, int type)
    {
        var so = GetCharacterSO((CharacterType)type);
        if (p != null && so != null) ApplyCharacterFlipLocal(p, so);
    }

    // ---------------------------------------------------------------- Abyss

    private List<KeyValuePair<PlayerData, CardData>> AbyssOptions(PlayerData owner)
    {
        var list = new List<KeyValuePair<PlayerData, CardData>>();
        if (owner == null) return list;
        foreach (var it in GetDonatableItems(owner, null)) if (it != null && !it.hiddenCurse) list.Add(new KeyValuePair<PlayerData, CardData>(owner, it));
        return list;
    }

    internal bool AbyssHasTargets(PlayerData owner) => AbyssOptions(owner).Count > 0;

    /// <summary>Abyss: destruye un objeto que controlas; si lo haces, pon un contador sobre Abyss (+1 de ataque por cada 2).</summary>
    internal void BeginAbyss(PlayerData owner, CardData abyss)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        if (abyss == null || abyss.attackPerCounters <= 0)
            abyss = owner.passiveItems.Find(c => c != null && c.attackPerCounters > 0) ?? owner.activeItems.Find(c => c != null && c.attackPerCounters > 0);
        var opts = AbyssOptions(owner);
        if (opts.Count == 0) return;
        var ab = abyss;
        Action<int> onPick = idx =>
        {
            if (idx < 0 || idx >= opts.Count) return; // no eligió: no destruye ni gana contador
            var it = opts[idx].Value;
            if (!owner.activeItems.Contains(it) && !owner.passiveItems.Contains(it)) return;
            LogGame($"{LogName(owner)} destruye {LogCard(it)} ({LogCardName("Abyss")})");
            DiscardOwnedItem(owner, it);
            if (ab != null) AddCounters(owner, ab, 1);
        };
        _cardDecision = new CardDecision { player = owner, card = opts[0].Value, itemOptions = opts, onPick = onPick, kind = KindAbyss, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, opts[0].Value, true);
        ShowCardDecisionLocal(owner, opts[0].Value, KindAbyss, null, null, opts, CardDecisionOptionIds);
    }

    // ---------------------------------------------------------------- Dead Weight

    /// <summary>Dead Weight (pasiva): no recibes daño de combate con tiradas de ataque de N. Devuelve el objeto que lo previene.</summary>
    internal static CardData NoCombatDamageItemFor(PlayerData p, int attackRoll)
    {
        if (p == null) return null;
        foreach (var list in new[] { p.passiveItems, p.activeItems })
            foreach (var c in list) if (c != null && !c.silenced && c.noCombatDamageOnRoll > 0 && c.noCombatDamageOnRoll == attackRoll) return c;
        return null;
    }

    private List<KeyValuePair<PlayerData, CardData>> SilenceableItems()
    {
        var list = new List<KeyValuePair<PlayerData, CardData>>();
        if (players == null) return list;
        foreach (var o in players)
        {
            if (o == null) continue;
            foreach (var arr in new[] { o.activeItems, o.passiveItems })
                foreach (var it in arr)
                    if (it != null && !it.isEternal && !it.silenced && !it.hiddenCurse && it.cardType != CardType.Soul && it.cardType != CardType.Curse)
                        list.Add(new KeyValuePair<PlayerData, CardData>(o, it));
        }
        return list;
    }

    private List<int> SilenceableMonsterSlots()
    {
        var list = new List<int>();
        var mgr = MonsterSlotManager.Instance;
        if (mgr == null) return list;
        var all = mgr.GetAllSlots();
        for (int i = 0; i < all.Count && i < 16; i++)
        {
            var s = all[i];
            if (s == null || s.IsItemSlot || !s.HasMonster()) continue; // The Revenant es un objeto eterno
            var m = s.CurrentMonster;
            if (m == null || m.silenced || IsMonsterDying(m) || !(m.cardType == CardType.Monster || m.cardType == CardType.Boss)) continue;
            list.Add(i);
        }
        return list;
    }

    internal bool DeadWeightHasTargets() => SilenceableItems().Count > 0 || SilenceableMonsterSlots().Count > 0;

    /// <summary>Dead Weight: silencia un monstruo o un objeto no eterno (pierde sus habilidades). Lo que tenga en la cadena se cancela.</summary>
    internal void BeginDeadWeight(PlayerData owner)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || owner == null) return;
        var items = SilenceableItems();
        var mons = SilenceableMonsterSlots();
        int total = items.Count + mons.Count;
        if (total == 0) return;
        var codes = mons.ConvertAll(i => ShopCodeMonsterBase + i);
        var monCards = new List<CardData>();
        var all0 = MonsterSlotManager.Instance.GetAllSlots();
        foreach (var i in mons) monCards.Add(all0[i].CurrentMonster);
        Action<int> onPick = idx =>
        {
            if (idx < 0 || idx >= total) idx = Random.Range(0, total); // obligatorio
            if (idx < items.Count)
            {
                var kv = items[idx];
                if (!kv.Key.activeItems.Contains(kv.Value) && !kv.Key.passiveItems.Contains(kv.Value)) return;
                SilenceItem(owner, kv.Key, kv.Value);
                return;
            }
            int j = idx - items.Count;
            var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            int si = mons[j];
            if (all == null || si >= all.Count || all[si] == null || all[si].CurrentMonster != monCards[j]) return; // ya no está
            SilenceMonster(owner, si, all[si]);
        };
        var first = items.Count > 0 ? items[0].Value : monCards[0];
        _cardDecision = new CardDecision { player = owner, card = first, itemOptions = items, shopSlotOptions = codes, onPick = onPick, kind = KindDeadWeight, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(owner, first, true);
        ShowCardDecisionLocal(owner, first, KindDeadWeight, null, null, items, CardDecisionOptionIds);
    }

    private void SilenceItem(PlayerData by, PlayerData owner, CardData item)
    {
        if (item == null || item.silenced) return;
        item.silenced = true;
        StripSilenced(item);
        LogGame($"{LogName(by)} silencia {LogCard(item)} de {LogName(owner)} hasta el final del turno: pierde sus habilidades ({LogCardName("Dead Weight")})");
        OnCardSilenced?.Invoke(0, owner != null ? owner.playerId : -1, item.cardId, true);
        CancelPendingLinksOf(item);
        if (owner != null) { OnItemStateChanged?.Invoke(owner, item); OnItemsChanged?.Invoke(owner); }
    }

    private void SilenceMonster(PlayerData by, int slotIndex, MonsterSlot slot)
    {
        var m = slot != null ? slot.CurrentMonster : null;
        if (m == null || m.silenced) return;
        m.silenced = true;
        StripSilenced(m);
        LogGame($"{LogName(by)} silencia a {LogCard(m)} hasta el final del turno: pierde su habilidad ({LogCardName("Dead Weight")})");
        OnCardSilenced?.Invoke(1, slotIndex, m.cardId, true);
        CancelPendingLinksOf(m);
        slot.UpdateAttackDisplay();
    }

    /// <summary>Servidor, al final de cada turno: se acaban todos los silencios de Dead Weight (monstruos y objetos recuperan sus habilidades).</summary>
    private void EndSilencesAtEndOfTurn()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || _silenceSnapshots.Count == 0) return;
        ClearAllSilencesLocal();
        LogGame($"Terminan los silencios de {LogCardName("Dead Weight")}");
        OnCardSilenced?.Invoke(2, -1, -1, false);
    }

    private void ClearAllSilencesLocal()
    {
        foreach (var c in new List<CardData>(_silenceSnapshots.Keys)) if (c != null) c.silenced = false;
        ReconcileSilenced(); // devuelve las habilidades ya mismo (no al frame siguiente)
        if (players != null) foreach (var p in players) if (p != null) OnItemsChanged?.Invoke(p);
        var mgr = MonsterSlotManager.Instance;
        if (mgr != null) foreach (var s in mgr.GetAllSlots()) if (s != null && s.HasMonster()) s.UpdateAttackDisplay();
    }

    internal void Network_MirrorSilence(int kind, int a, int cardId, bool on)
    {
        if (kind == 2) { ClearAllSilencesLocal(); return; } // fin del turno
        if (kind == 0)
        {
            var owner = GetPlayer(a);
            if (owner == null) return;
            var item = owner.activeItems.Find(c => c != null && c.cardId == cardId) ?? owner.passiveItems.Find(c => c != null && c.cardId == cardId);
            if (item == null) return;
            item.silenced = on;
            if (on) StripSilenced(item);
            OnItemsChanged?.Invoke(owner);
            return;
        }
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (all == null || a < 0 || a >= all.Count || all[a] == null) return;
        var m = all[a].CurrentMonster;
        if (m == null || m.cardId != cardId) return;
        m.silenced = on;
        if (on) StripSilenced(m);
        all[a].UpdateAttackDisplay();
    }

    /// <summary>Lo que la carta silenciada tenga pendiente en la cadena se cancela (animación de Butter Bean: temblor y X roja).</summary>
    private void CancelPendingLinksOf(CardData c)
    {
        if (c == null || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var l in new List<ChainLink>(Chain.Links))
            if (l != null && l.state == ChainLinkState.Pending && l.kind != ChainLinkKind.Roll && (l.card == c || l.sourceCard == c))
                Chain.ForceCancel(l);
    }

    /// <summary>PushChainLink: un efecto de una carta silenciada (monstruo con efecto por nombre, etc.) entra cancelado.</summary>
    private void CancelIfSilencedSource(ChainLink l)
    {
        if (l == null || l.kind == ChainLinkKind.Roll || NetworkPrototypeHelper.IsRemoteClient) return;
        bool sil = (l.card != null && l.card.silenced && l.card.cardType != CardType.Loot) || (l.sourceCard != null && l.sourceCard.silenced);
        if (!sil) return;
        Debug.Log($"[Dead Weight] Se cancela '{l.label}': la carta está silenciada");
        Chain.ForceCancel(l);
    }

    // ---- Quitar / devolver las habilidades impresas (monstruos y objetos)
    //
    // Silenciar = todo lo que la carta impresa define como habilidad (disparadores, habilidades activables, modificadores pasivos,
    // campos especiales: "+1 Loot", "previene daño", "tus tiradas +1"...) vuelve a su valor vacío, así ningún camino del código
    // (genérico o por campo) la encuentra. Se guarda lo que tenía y se devuelve tal cual al terminar el turno o al salir de juego.
    // Las estadísticas, la recompensa y el estado del objeto (cargado, contadores, copia de Glitch/Modeling Clay) no se tocan.

    private static readonly HashSet<string> s_silenceKeep = new HashSet<string>
    {
        "cardId", "cardName", "cardType", "description", "effectDescription", "frontSprite", "backSprite", "frontSpritePath",
        "sourceScriptableObject", "health", "diceRequirement", "attackDamage", "rewardCoins", "rewardLootCards", "rewardTreasure",
        "rewardSoulsMin", "rewardSoulsMax", "monsterKind", "isUnique", "autoAssignBackSprite", "isEternal", "monsterRank", "bossSouls",
        "silenced", "flipped", "counters", "isReady", "roomHealthBonus",
        // estructura del objeto: sigue siendo el mismo tipo de objeto (activo/pasivo, de un uso), solo que sin habilidades
        "isPassive", "itemActivationType", "isSingleUse", "canPlayOnOtherTurn", "hiddenCurse", "triggerSpent", "price", "cost",
        "copyOriginal", "copySource", "copyPermanent", "copyOneShot", "flipSideMonster",
    };
    private static FieldInfo[] s_abilityFields;

    private static FieldInfo[] AbilityFields()
    {
        if (s_abilityFields != null) return s_abilityFields;
        var list = new List<FieldInfo>();
        foreach (var f in typeof(CardData).GetFields(BindingFlags.Public | BindingFlags.Instance))
            if (!s_silenceKeep.Contains(f.Name) && !f.IsInitOnly && !f.IsLiteral) list.Add(f);
        s_abilityFields = list.ToArray();
        return s_abilityFields;
    }

    private static bool IsEmptyValue(object v, object blank)
    {
        if (v == null) return true;
        if (v is System.Collections.IList l) return l.Count == 0;
        if (v is string s) return string.IsNullOrEmpty(s) && (blank == null || (blank is string bs && string.IsNullOrEmpty(bs)));
        return Equals(v, blank);
    }

    private static object EmptyValueFor(FieldInfo f, object blank)
    {
        if (typeof(System.Collections.IList).IsAssignableFrom(f.FieldType) && !f.FieldType.IsArray)
            return blank is System.Collections.IList ? Activator.CreateInstance(f.FieldType) : null;
        return blank;
    }

    private readonly Dictionary<CardData, Dictionary<FieldInfo, object>> _silenceSnapshots = new Dictionary<CardData, Dictionary<FieldInfo, object>>();

    /// <summary>Le quita a 'c' todo lo que tenga como habilidad (lo que tiene ahora: también lo que copió Glitch / Modeling Clay).</summary>
    private void StripSilenced(CardData c)
    {
        if (c == null || _silenceSnapshots.ContainsKey(c)) return;
        var blank = new CardData(0, "", c.cardType, "");
        var snap = new Dictionary<FieldInfo, object>();
        foreach (var f in AbilityFields())
        {
            object cur = f.GetValue(c), bv = f.GetValue(blank);
            if (IsEmptyValue(cur, bv)) continue;
            snap[f] = cur;
            f.SetValue(c, EmptyValueFor(f, bv));
        }
        _silenceSnapshots[c] = snap;
    }

    private void RestoreSilenced(CardData c)
    {
        if (c == null || !_silenceSnapshots.TryGetValue(c, out var snap)) return;
        var blank = new CardData(0, "", c.cardType, "");
        foreach (var kv in snap)
        {
            // Lo que ganó mientras estaba silenciado (un bufo de otra carta) se respeta: solo se devuelve lo que sigue vacío
            var cur = kv.Key.GetValue(c);
            if (IsEmptyValue(cur, kv.Key.GetValue(blank))) kv.Key.SetValue(c, kv.Value);
        }
        _silenceSnapshots.Remove(c);
    }

    /// <summary>Guardar partida: los campos de una carta silenciada se guardan con su valor real (al cargar se vuelve a silenciar).</summary>
    internal bool TryGetSilencedOriginal(CardData c, FieldInfo f, out object value)
    {
        value = null;
        return c != null && _silenceSnapshots.TryGetValue(c, out var snap) && snap.TryGetValue(f, out value);
    }

    private readonly HashSet<CardData> _silInPlay = new HashSet<CardData>();
    private readonly List<CardData> _silTmp = new List<CardData>();
    private readonly List<CardData> _silGone = new List<CardData>();

    /// <summary>
    /// Todos los procesos, cada frame: las cartas silenciadas en juego quedan sin habilidades (también tras cargar una partida o al llegar
    /// el aviso del servidor); las que dejan de estar silenciadas o salen de juego las recuperan (y pierden la marca).
    /// </summary>
    private void ReconcileSilenced()
    {
        var mgr = MonsterSlotManager.Instance;
        _silInPlay.Clear();
        if (mgr != null)
        {
            _silTmp.Clear();
            foreach (var s in mgr.GetAllSlots()) if (s != null) s.CollectMonsterData(_silTmp);
            foreach (var m in _silTmp) if (m != null) _silInPlay.Add(m);
        }
        if (players != null)
            foreach (var p in players)
            {
                if (p == null) continue;
                foreach (var it in p.activeItems) if (it != null) _silInPlay.Add(it);
                foreach (var it in p.passiveItems) if (it != null) _silInPlay.Add(it);
            }
        foreach (var c in _silInPlay) if (c.silenced && !_silenceSnapshots.ContainsKey(c)) StripSilenced(c);
        if (_silenceSnapshots.Count == 0) return;
        _silGone.Clear();
        foreach (var c in _silenceSnapshots.Keys) if (c == null || !c.silenced || !_silInPlay.Contains(c)) _silGone.Add(c);
        foreach (var c in _silGone)
        {
            if (c == null) { _silenceSnapshots.Remove(c); continue; }
            c.silenced = false;
            RestoreSilenced(c);
        }
    }
}
