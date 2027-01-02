using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

/// <summary>
/// Monstruos especiales: eventos (se resuelven al revelarse), maldiciones (se dan a un jugador al revelarse), efectos globales de
/// monstruos en un espacio atacable (benditos/malditos) y efectos al morir. Solo servidor/offline.
/// </summary>
public partial class GameManager
{
    /// <summary>Servidor: el stat de dado de un monstruo cambió (buff temporal). El bridge lo replica a los clientes.</summary>
    public event Action<CardData> OnMonsterDiceChanged;

    /// <summary>true mientras se llenan los espacios iniciales: ahí los eventos/maldiciones no se resuelven (van al fondo del mazo).</summary>
    public bool RevealingInitialSlots { get; set; }

    // ---------------------------------------------------------------- Revelar la cima del mazo de monstruos

    /// <summary>
    /// Revela cartas del mazo de monstruos hasta salir un monstruo de combate, sin resolver eventos/maldiciones. Solo se usa en el llenado
    /// inicial (se apartan y vuelven al mazo) o sin jugador activo (vuelven al mazo); en partida se usa DrawRawMonster y la carta se coloca.
    /// </summary>
    internal CardData RevealMonsterCard()
    {
        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            // El cliente nunca resuelve eventos (lo hace el servidor); en el llenado inicial salta los especiales igual que el servidor
            for (int guard = 0; guard < 40; guard++)
            {
                var cc = DrawCard(DeckType.Monster, null);
                if (cc == null || cc.monsterKind == MonsterKind.Normal || !RevealingInitialSlots) return cc;
                _heldSpecialMonsters.Add(cc);
            }
            return null;
        }
        for (int guard = 0; guard < 40; guard++)
        {
            var c = DrawCard(DeckType.Monster, null);
            if (c == null) return null;
            if (c.monsterKind == MonsterKind.Normal) return c;
            if (RevealingInitialSlots) { _heldSpecialMonsters.Add(c); continue; } // al iniciar la partida no pueden salir: se apartan y vuelven al mazo después
            // fuera del llenado inicial (sin jugador activo): vuelve al mazo en un lugar al azar
            var dk = GetDeck(DeckType.Monster); dk.Insert(UnityEngine.Random.Range(0, dk.Count + 1), c); ReturnHeldSpecialMonsters(); return null;
        }
        return null;
    }

    internal int _specialsInProgress;

    /// <summary>Roba la carta superior del mazo de monstruos tal cual (sea monstruo, evento o maldición).</summary>
    internal CardData DrawRawMonster() => DrawCard(DeckType.Monster, null);

    private ChainLink BuildSpecialLink(CardData c, PlayerData active)
    {
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = c, label = c.cardName };
        if (c.monsterKind == MonsterKind.Event)
        {
            link.resolve = () =>
            {
                // El jugador activo murió: el evento no hace nada y va al descarte (PlacedSpecialRoutine lo descarta)
                if (active == null || active.health <= 0) return true;
                if (c.onRevealEffects != null)
                    foreach (var fx in c.onRevealEffects) fx?.Execute(active, c, this, null);
                return true;
            };
        }
        else
        {
            link.resolve = () =>
            {
                // El jugador activo murió (p.ej. revelada al morir en combate): nadie la entrega, se descarta (PlacedSpecialRoutine la manda al descarte)
                if (active == null || active.health <= 0) return true;
                var options = new List<PlayerData>();
                foreach (var p in players) if (p != null && p.health > 0) options.Add(p);
                if (options.Count == 0) options.Add(active);
                BeginPlayerPick(active, options, i => GiveCurse(i >= 0 && i < options.Count ? options[i] : active, c), 15);
                return true;
            };
        }
        return link;
    }

    private IEnumerator WaitChainIdle(bool waitSpecials)
    {
        yield return null;
        int idleFrames = 0;
        while (idleFrames < 3) // sin límite de tiempo (pruebas)
        {
            bool busy = Chain.IsRunning || Chain.IsResolving || IsCardDecisionOpen || _rollsInFlight > 0 || _bossRushActive > 0 || (waitSpecials && _specialsInProgress > 0); // Boss Rush!: el evento sale de su espacio al terminar
            idleFrames = busy ? 0 : idleFrames + 1;
            yield return null;
        }
    }

    /// <summary>
    /// Un evento/maldición ya está colocado sobre 'slot' (como base si el espacio estaba vacío al reponerlo, o encima si salió de un ataque al mazo):
    /// hace su efecto en la cadena y, al terminar, sale del espacio (el evento va al descarte; la maldición ya pasó a un jugador).
    /// </summary>
    internal void ResolvePlacedSpecial(MonsterSlot slot, CardData card, PlayerData active, bool overlay, bool fromDeckAttack)
    {
        StartCoroutine(PlacedSpecialRoutine(slot, card, active, overlay, fromDeckAttack));
    }

    private IEnumerator PlacedSpecialRoutine(MonsterSlot slot, CardData card, PlayerData active, bool overlay, bool fromDeckAttack)
    {
        _specialsInProgress++;
        yield return new WaitForSeconds(0.9f); // se ve la carta colocada antes de que haga su efecto
        if (active == null) active = GetCurrentPlayer();
        PushChainLink(BuildSpecialLink(card, active));
        yield return StartCoroutine(WaitChainIdle(false));
        yield return new WaitForSeconds(0.3f);

        // Sale del espacio
        if (slot != null && slot.CurrentMonster == card)
        {
            if (overlay) slot.RemoveTopMonsterOnly(); else slot.ClearMonster();
        }
        // Algo ya lo puso en el descarte mientras se resolvía (Dice Room!!!!!: "pon cada monstruo en el descarte"): no se descarta
        // otra vez (antes volaba dos veces al descarte y quedaba repetido en la pila)
        bool alreadyDiscarded = GetDiscardPile(CardType.Monster).Contains(card);
        if (!alreadyDiscarded && (card.monsterKind == MonsterKind.Event ? !ConsumeEventBecameSoul(card) : !AnyHolds(card))) DiscardMonster(card, slot != null ? slot.transform.position : Vector3.zero);
        if (slot != null) NotifyMonsterSlotContentChanged(slot);
        if (slot != null && !slot.HasMonster() && MonsterSlotManager.Instance != null)
        {
            MonsterSlotManager.Instance.DrawMonsterToSlot(slot);
            NotifyMonsterSlotContentChanged(slot); // el monstruo repuesto también debe llegar a los demás jugadores
        }
        _specialsInProgress--;

        // Un evento revelado por un ataque al mazo gasta ese ataque: termina aquí (solo se puede atacar otra vez si el efecto lo concede)
        if (fromDeckAttack)
        {
            awaitingDeckOverlayPlacement = false; pendingDeckOverlayPlayer = null; pendingDeckOverlayMonster = null;
        }
    }

    private bool AnyHolds(CardData c)
    {
        foreach (var p in players) if (p != null && (p.passiveItems.Contains(c) || p.activeItems.Contains(c))) return true;
        return false;
    }

    /// <summary>Espera a que la cadena y cualquier decisión pendiente terminen y entonces ejecuta 'then'.</summary>
    internal void RunWhenChainIdle(Action then)
    {
        StartCoroutine(RunWhenChainIdleRoutine(then));
    }

    // Reposiciones de espacios de monstruo pendientes (puede salir un evento/maldición): el turno no termina hasta que se coloquen
    private int _idleActionsPending;
    internal bool MonsterRefillPending => _idleActionsPending > 0 || _specialsInProgress > 0;

    private IEnumerator RunWhenChainIdleRoutine(Action then)
    {
        _idleActionsPending++;
        try
        {
            yield return null;
            int idleFrames = 0;
            while (idleFrames < 3) // sin límite de tiempo (pruebas)
            {
                bool busy = Chain.IsRunning || Chain.IsResolving || IsCardDecisionOpen || _rollsInFlight > 0 || _specialsInProgress > 0 || _roomPrompt != null; // _roomPrompt: la pregunta de pasar de habitación se responde antes de reponer
                idleFrames = busy ? 0 : idleFrames + 1;
                yield return null;
            }
            yield return new WaitForSeconds(0.4f); // pausa para ver el resultado antes de revelar la siguiente
            try { then?.Invoke(); }
            catch (Exception ex) { Debug.LogError($"[GameManager] RunWhenChainIdle: {ex}"); }
        }
        finally { _idleActionsPending = Mathf.Max(0, _idleActionsPending - 1); }
    }

    // Eventos/maldiciones reveladas al llenar los espacios iniciales: se apartan y se devuelven al mazo (en posiciones al azar) al terminar
    private readonly List<CardData> _heldSpecialMonsters = new List<CardData>();

    internal void ReturnHeldSpecialMonsters()
    {
        if (_heldSpecialMonsters.Count == 0) return;
        var deck = GetDeck(DeckType.Monster);
        foreach (var c in _heldSpecialMonsters) deck.Insert(UnityEngine.Random.Range(0, deck.Count + 1), c);
        _heldSpecialMonsters.Clear();
    }

    // ---------------------------------------------------------------- Maldiciones

    internal static bool IsCurse(CardData c) => c != null && c.cardType == CardType.Monster && c.monsterKind == MonsterKind.Curse;

    /// <summary>La maldición pasa a 'target': queda en su tablero como un objeto eterno pasivo (no se puede perder salvo muriendo o con Dagaz).</summary>
    internal void GiveCurse(PlayerData target, CardData curse)
    {
        if (target == null || curse == null) return;
        curse.isPassive = true;
        curse.isEternal = true;
        // Sale del espacio de monstruos y vuela a la carta de personaje de quien la recibe; al llegar queda en su tablero
        MonsterSlot from = null;
        if (MonsterSlotManager.Instance != null)
            foreach (var s in MonsterSlotManager.Instance.GetAllSlots())
                if (s != null && s.CurrentMonster == curse) { from = s; break; }
        if (from == null) { GrantLootAsItem(target, curse); return; }
        Vector3 start = from.transform.position;
        if (from.HasOverlay()) from.RemoveTopMonsterOnly(); else from.ClearMonster();
        NotifyMonsterSlotContentChanged(from);
        OnCurseFlight?.Invoke(target, curse, start);
        StartCoroutine(Busy(GiveCurseFlightRoutine(target, curse, start)));
    }

    /// <summary>Servidor: una maldición vuela de un espacio de monstruos a un jugador (para animarlo en los clientes).</summary>
    public event Action<PlayerData, CardData, Vector3> OnCurseFlight;

    private IEnumerator GiveCurseFlightRoutine(PlayerData target, CardData curse, Vector3 start)
    {
        yield return StartCoroutine(CurseFlightVisual(target, curse, start));
        GrantLootAsItem(target, curse);
    }

    internal void Network_MirrorCurseFlight(PlayerData target, CardData curse, Vector3 start)
    {
        if (target == null || curse == null) return;
        StartCoroutine(CurseFlightVisual(target, curse, start));
    }

    private IEnumerator CurseFlightVisual(PlayerData target, CardData curse, Vector3 start)
    {
        var cam = Camera.main;
        Sprite front = curse.frontSprite;
        if (front == null && !string.IsNullOrEmpty(curse.frontSpritePath)) front = Resources.Load<Sprite>(curse.frontSpritePath);
        if (cam == null || front == null) yield break;
        start.z = 0f;
        Vector3 end = start;
        PlayerBoardDisplay board = null;
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(target.playerId, out board) && board != null)
            end = board.characterCardRenderer != null ? board.characterCardRenderer.transform.position : board.transform.position;
        end.z = 0f;

        var go = new GameObject("CurseFlight");
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = front;
        sr.sortingLayerID = TopSortingLayerId();
        sr.sortingOrder = 2500;
        float worldH = cam.orthographic ? cam.orthographicSize * 2f : 10f;
        float spriteH = Mathf.Max(0.01f, front.bounds.size.y);
        float baseScale = worldH * 0.17f / spriteH; // tamaño aproximado de una carta en un espacio de monstruos
        go.transform.position = start;
        go.transform.localScale = Vector3.one * baseScale;
        try
        {
            Vector3 mid = (start + end) * 0.5f;
            mid.y += worldH * 0.1f;
            var seq = DOTween.Sequence().SetUpdate(true);
            seq.Append(go.transform.DOScale(baseScale * 1.15f, 0.2f).SetEase(Ease.OutBack));            // se levanta del espacio
            seq.Append(go.transform.DOPath(new[] { start, mid, end }, 0.7f, PathType.CatmullRom, PathMode.Full3D).SetEase(Ease.InOutQuad));
            seq.Join(go.transform.DOScale(baseScale * 0.6f, 0.7f).SetEase(Ease.InQuad));
            seq.Join(go.transform.DORotate(new Vector3(0f, 0f, -12f), 0.7f).SetEase(Ease.InOutQuad));
            seq.Append(sr.DOFade(0f, 0.15f));
            yield return seq.WaitForCompletion();
            if (board != null && board.characterCardRenderer != null)
            {
                var ch = board.characterCardRenderer.transform;
                SafeFx.Punch(ch, Vector3.one * 0.12f, 0.35f, 6, 0.6f, unscaled: true); // golpe en la carta de personaje al recibirla (vuelve siempre a su tamaño)
            }
        }
        finally
        {
            if (go != null) Destroy(go);
        }
    }

    internal bool AnyCurseInPlay()
    {
        foreach (var p in players) if (p != null && CursesOf(p).Count > 0) return true;
        return false;
    }

    private static List<CardData> CursesOf(PlayerData p)
    {
        var list = new List<CardData>();
        if (p == null) return list;
        foreach (var c in p.passiveItems) if (IsCurse(c)) list.Add(c);
        foreach (var c in p.activeItems) if (IsCurse(c)) list.Add(c);
        return list;
    }

    /// <summary>La maldición se destruye: sale del tablero de 'owner' y va al descarte de monstruos.</summary>
    internal void DestroyCurse(PlayerData owner, CardData curse)
    {
        if (owner == null || curse == null) return;
        Vector3 pos = Vector3.zero;
        PlayerBoardDisplay board = null;
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(owner.playerId, out var b) && b != null)
        {
            board = b;
            pos = GetItemWorldPositionBeforeRemoval(board, curse);
        }
        if (!owner.passiveItems.Remove(curse)) owner.activeItems.Remove(curse);
        if (board != null) board.ForceRefreshItems();
        SuppressDiscardVisuals(CardType.Monster);
        monsterDiscard.Add(curse);
        OnCardDiscarded?.Invoke(owner, curse);
        OnDeathPenaltyItemDiscarded?.Invoke(owner, curse, pos); // espejo de red: lo saca de la lista en los demás procesos
        AnimateItemToDiscard(curse, owner, pos);
    }

    /// <summary>Tras pagar las penalizaciones de muerte, las maldiciones del jugador se destruyen.</summary>
    internal void DestroyAllCursesOf(PlayerData p)
    {
        foreach (var c in CursesOf(p)) DestroyCurse(p, c);
    }

    /// <summary>Dagaz (opción 1): elige una maldición en juego (en el tablero) y se destruye.</summary>
    internal void BeginDestroyCurse(PlayerData chooser)
    {
        var options = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var p in players) foreach (var c in CursesOf(p)) options.Add(new KeyValuePair<PlayerData, CardData>(p, c));
        if (options.Count == 0) return;
        BeginItemPick(chooser, options, i => { if (i >= 0 && i < options.Count) DestroyCurse(options[i].Key, options[i].Value); }, 16);
    }

    // ---------------------------------------------------------------- Devil Deal

    internal void BeginDevilDeal(PlayerData player, CardData card = null)
    {
        if (player == null) return;
        BeginChoice(player, ChoiceSetDevilDeal, 0, idx =>
        {
            // El daño entra en la cadena como su propio eslabón: se puede responder (p.ej. prevenirlo con Loot) antes de recibirlo
            if (idx == 1)
            {
                GiveLootCards(player, 2);
                PushDevilDealDamage(player, card, 1, null);
            }
            else if (idx == 2)
            {
                PushDevilDealDamage(player, card, 2, () => GrantGuppyItem(player));
            }
            // 0 (o sin respuesta): solo se descarta (el evento ya va al descarte al resolverse)
        });
    }

    private void PushDevilDealDamage(PlayerData player, CardData card, int damage, Action after)
    {
        var link = new ChainLink
        {
            kind = ChainLinkKind.Trigger, owner = player, card = card,
            label = $"{(card != null ? card.cardName : "Devil Deal")}: recibe {damage} de daño"
        };
        link.resolve = () =>
        {
            ChangePlayerHealth(player, -damage);
            after?.Invoke();
            return true;
        };
        PushChainLink(link);
    }

    /// <summary>"Busca un objeto de Guppy en el mazo de Tesoros, gánalo, luego mezcla el mazo."</summary>
    private void GrantGuppyItem(PlayerData player)
    {
        // "Busca": el jugador ve todos los objetos de Guppy del mazo y elige cuál gana
        var opts = treasureDeck.FindAll(c => c != null && c.isGuppy);
        if (opts.Count == 0) { ShuffleDeck(treasureDeck); return; }
        System.Action<CardData> take = guppy =>
        {
            if (guppy == null || !treasureDeck.Remove(guppy)) return;
            ShuffleDeck(treasureDeck);
            treasureDeck.Add(guppy); // la cima del mazo de Tesoros es el final
            GrantTreasureToPlayer(player);
        };
        if (opts.Count == 1) { take(opts[0]); return; }
        BeginCardPick(player, opts, i => take(i >= 0 && i < opts.Count ? opts[i] : opts[UnityEngine.Random.Range(0, opts.Count)]), KindGuppyPick); // sin respuesta: uno al azar
    }

    // ---------------------------------------------------------------- Efectos globales de monstruos (espacio atacable)

    /// <summary>Cada monstruo visible (el de arriba de cada espacio) con un disparador 'ev' que coincida apila su efecto en la cadena.</summary>
    /// <summary>El monstruo de arriba de cada espacio en este momento.</summary>
    internal List<CardData> VisibleMonsters()
    {
        var list = new List<CardData>();
        if (MonsterSlotManager.Instance == null) return list;
        foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
        {
            var m = slot != null ? slot.CurrentMonster : null;
            if (m != null) list.Add(m);
        }
        return list;
    }

    /// <summary>'monsters' = los que reaccionan (null = los visibles ahora).</summary>
    internal void FireMonsterGlobalTriggers(TriggerEvent ev, PlayerData subject, TriggerContext ctx, List<CardData> monsters = null)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || MonsterSlotManager.Instance == null) return;
        if (subject == null) subject = GetCurrentPlayer(); // tirada sin dueño declarado (algunas cartas de Loot/Tesoro): se asume el jugador activo
        foreach (var m in monsters ?? VisibleMonsters())
        {
            if (m == null || m.passiveTriggers == null || m.monsterKind != MonsterKind.Normal) continue;
            foreach (var trig in m.passiveTriggers)
            {
                if (trig == null || trig.trigger != ev || trig.effects == null || trig.effects.Count == 0) continue;
                if (trig.rollValueFilter > 0 && (ctx == null || ctx.amount != trig.rollValueFilter)) continue;
                if (trig.attackRollOnly && (ctx == null || !ctx.isAttackRoll)) continue;
                if (trig.onlyOnOwnTurn && subject != GetCurrentPlayer()) continue; // en monstruos: solo lo que haga el jugador activo (Cursed Mom's Hand)
                var captured = trig; var monster = m;
                var context = ctx ?? new TriggerContext();
                var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = subject, card = monster, label = string.IsNullOrEmpty(trig.description) ? monster.cardName : trig.description };
                link.resolve = () =>
                {
                    OnPassiveItemTriggered?.Invoke(subject, monster); // aviso con la carta para todos (aunque nadie pueda responder en la cadena)
                    var prev = CurrentTrigger;
                    CurrentTrigger = context;
                    try { foreach (var fx in captured.effects) fx?.Execute(subject, monster, this, null); }
                    finally { CurrentTrigger = prev; }
                    return true;
                };
                PushChainLink(link);
            }
        }
    }

    /// <summary>La tirada ya se resolvió (y, si era de ataque, su daño ya se aplicó): ahora reaccionan los monstruos con efecto global.</summary>
    // Disparadores de "cada vez que un jugador tire un N" aún por salir: el combate no aplica el golpe ni deja volver a tirar hasta que salgan
    private int _rollGlobalsPending;
    internal bool RollGlobalsPending => _rollGlobalsPending > 0;

    private IEnumerator FireRollGlobalsAfterResolution(PlayerData roller, int value, bool attackRoll, List<CardData> monsters = null, CardData attackTarget = null)
    {
        _rollGlobalsPending++;
        try
        {
            int serial = _turnSerial;
            yield return null;
            yield return null;
            // Esperar a que la cadena termine las interacciones pendientes. En combate contra un monstruo estos efectos van ANTES
            // del golpe (el combate los espera); en un ataque a un jugador, después de aplicar su resultado
            while ((_chain != null && _chain.ResolutionHold != null && _chain.ResolutionHold()) || (attackRoll && _pvpRolling))
                yield return null;
            if (serial != _turnSerial) yield break; // el turno ya terminó (p.ej. murió y pagó penalizaciones): el efecto "hasta el final del turno" no pasa al siguiente
            FireRollGlobalsNow(roller, value, attackRoll, monsters, attackTarget);
        }
        finally { _rollGlobalsPending = Mathf.Max(0, _rollGlobalsPending - 1); }
    }

    private void FireRollGlobalsNow(PlayerData roller, int value, bool attackRoll, List<CardData> monsters, CardData attackTarget = null)
    {
        FireRoomRollTriggers(roller, value); // Floor Spikes
        FireMonsterGlobalTriggers(TriggerEvent.OnAnyRoll, roller, new TriggerContext { amount = value, isAttackRoll = attackRoll, roller = roller, attackTarget = attackRoll ? attackTarget : null }, monsters);
        // Objetos con "cada vez que un jugador tire un N" (Cheese Grater, Charged Baby): de cada jugador, en orden de turno
        foreach (var p in PlayersInTurnOrder())
            if (p != null) FireTrigger(TriggerEvent.OnAnyRoll, p, new TriggerContext { amount = value, isAttackRoll = attackRoll, roller = roller });
        // Bob's Brain: después de cada tirada de ataque de su dueño
        if (attackRoll && roller != null) FireTrigger(TriggerEvent.OnAttackRollResolved, roller, new TriggerContext { amount = value, isAttackRoll = true, roller = roller });
        if (attackRoll && roller != null) CheckEuthanasia(roller, value); // Euthanasia: mismo resultado dos veces seguidas → muere el monstruo atacado
    }

    // ---------------------------------------------------------------- Efectos al morir

    /// <summary>Un monstruo murió: sus efectos "cuando esto muera" entran en la cadena (quien lo derrotó es el dueño).</summary>
    internal void FireMonsterDeathEffects(CardData monster, PlayerData killer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || monster == null || monster.onDeathEffects == null || monster.onDeathEffects.Count == 0) return;
        var owner = killer ?? GetCurrentPlayer();
        int killRoll = _lastResolvedRoll; // Gaper: "cuando muera con una tirada de ataque de 6"
        bool anyLive = false;
        foreach (var fx in monster.onDeathEffects) if (!(fx is GrantExtraAttackEffect gx && gx.requireKillRoll > 0 && gx.requireKillRoll != killRoll)) anyLive = true;
        if (!anyLive) return; // ningún efecto aplica con esta tirada
        int rewardMult = DeathRewardMultiplier(monster);
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = owner, card = monster, label = rewardMult > 1 ? $"{monster.cardName} (recompensa x{rewardMult})" : monster.cardName };
        link.fizzleAsCancelled = true; // Peep sin The Bloat: X roja como una carta cancelada (Butter Bean)
        link.resolve = () =>
        {
            foreach (var fx in monster.onDeathEffects)
                if (fx is MonsterDeathActionEffect mda && !mda.CanTriggerWith(this, owner, null)) return false; // Peep sin The Bloat en el mazo: cancelado
            OnPassiveItemTriggered?.Invoke(owner, monster);
            NextRollCategory = RollCatReward; // las tiradas de "al morir" son recompensas (amarillo en la cadena)
            CurrentRewardMultiplier = rewardMult;
            try { foreach (var fx in monster.onDeathEffects) if (!(fx is GrantExtraAttackEffect gx && gx.requireKillRoll > 0 && gx.requireKillRoll != killRoll)) fx?.Execute(owner, monster, this, null); }
            finally { NextRollCategory = -1; CurrentRewardMultiplier = 1; }
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Buffs temporales a monstruos

    private readonly List<KeyValuePair<CardData, int>> _pendingTempDiceBuffs = new List<KeyValuePair<CardData, int>>();

    /// <summary>Cada monstruo visible gana +ataque / +dado hasta el final del turno.</summary>
    internal void ApplyTempBuffToAllMonsters(int attackDelta, int diceDelta)
    {
        if (MonsterSlotManager.Instance == null) return;
        foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
        {
            var m = slot != null ? slot.CurrentMonster : null;
            if (m == null) continue;
            if (attackDelta != 0) ApplyTemporaryAttackBuff(TargetSelection.ForMonster(m), attackDelta);
            if (diceDelta != 0)
            {
                m.diceRequirement += diceDelta;
                _pendingTempDiceBuffs.Add(new KeyValuePair<CardData, int>(m, diceDelta));
                slot.UpdateDiceDisplay();
                OnMonsterDiceChanged?.Invoke(m);
            }
        }
    }

    private void RevertTempDiceBuffs()
    {
        _damageHitsThisTurn.Clear(); // The Haunt: la cuenta de "cada segunda vez" es por turno
        if (_pendingTempDiceBuffs.Count == 0) return;
        foreach (var kv in _pendingTempDiceBuffs)
        {
            if (kv.Key == null) continue;
            kv.Key.diceRequirement -= kv.Value;
            if (MonsterSlotManager.Instance != null)
                foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
                    if (slot != null && slot.HasMonster() && slot.GetMonsterData() == kv.Key) slot.UpdateDiceDisplay();
            OnMonsterDiceChanged?.Invoke(kv.Key);
        }
        _pendingTempDiceBuffs.Clear();
    }

    internal void Network_MirrorMonsterDiceChanged(CardData monster, int newDice)
    {
        if (monster == null) return;
        monster.diceRequirement = newDice;
        if (MonsterSlotManager.Instance != null)
            foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
                if (slot != null && slot.HasMonster() && slot.GetMonsterData() == monster) slot.UpdateDiceDisplay();
    }

    // ---------------------------------------------------------------- Fin de turno (maldiciones)

    private bool _endTurnTriggersFired;
    private bool _activeDiedThisTurn; // el jugador del turno murió durante su turno
    private bool _triggerCursesOnly;  // FireTrigger: solo las maldiciones (fin del turno de un jugador muerto)
    private bool _endOfTurnResolving; // efectos de "al final de tu turno" resolviéndose: sin ventana de respuesta

    /// <summary>Al terminar el turno: los efectos de "al final de tu turno" entran en la cadena y el turno espera a que se resuelvan. Devuelve true si hay que esperar.</summary>
    private bool FireEndOfTurnTriggersAndWait(PlayerData ending)
    {
        if (_endTurnTriggersFired || NetworkPrototypeHelper.IsRemoteClient || ending == null) return false;
        _endTurnTriggersFired = true;
        // Murió en su turno: sus objetos no activan "al final de tu turno", pero sus maldiciones sí
        // (solo las que aún tiene: si la perdió con esa muerte ya no está entre sus cartas)
        bool died = _activeDiedThisTurn || ending.health <= 0;
        _endOfTurnResolving = true; // antes de apilar: la cadena que arranca ya no abre ventana
        _triggerCursesOnly = died;
        bool fired;
        // Todo en un lote: la cadena no arranca hasta tener apilados todos los efectos de fin de turno (antes el primero
        // arrancaba la cadena solo y se resolvía antes que los apilados después, aunque quedaba a la izquierda)
        BeginChainBatch();
        try
        {
            try { fired = FireTrigger(TriggerEvent.OnEndOfTurn, ending); }
            finally { _triggerCursesOnly = false; }
            if (FireRoomEndOfTurnLinks(ending)) fired = true; // Bum-Bo Is Loose! / Butter Fingers
            if (!died && FireTaintedEndOfTurn(ending)) fired = true; // Hypercoagulation / Glitch
            if (FirePlanCEndOfTurn(ending)) fired = true; // Plan C: mueren todos los jugadores
            if (PushLemegetonEnd(ending)) fired = true; // Lemegeton: destruye un objeto no eterno (aunque haya muerto: su turno igual termina)
        }
        finally { EndChainBatch(); }
        if (!fired) { _endOfTurnResolving = false; return false; }
        StartCoroutine(EndTurnWhenChainIdle());
        return true;
    }

    private IEnumerator EndTurnWhenChainIdle()
    {
        yield return null;
        // También los disparadores de "cada vez que un jugador tire un N" que aún no se apilaron (AAA Battery tira → Dark Arts):
        // salen un par de frames después de la tirada y antes el turno terminaba en ese hueco, resolviéndose ya en el turno siguiente
        System.Func<bool> busy = () => Chain.IsRunning || Chain.IsResolving || _rollGlobalsPending > 0 || _rollsInFlight > 0
                                       || (_chain != null && _chain.ResolutionHold != null && _chain.ResolutionHold());
        while (true)
        {
            while (busy()) yield return null;
            yield return new WaitForSeconds(0.2f);
            if (!busy()) break; // algo se apiló durante la pausa: se espera de nuevo
        }
        _endOfTurnResolving = false;
        EndCurrentTurn();
    }
}
