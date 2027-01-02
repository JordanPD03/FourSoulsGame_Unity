using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Trinkets (Loot que se vuelve objeto) y efectos pasivos con disparador: cuando ocurre un evento (ganar monedas, inicio de
/// turno, tirada de ataque) los efectos pasivos de los objetos del jugador entran SOLOS en la cadena como eslabones de tipo
/// Trigger (no cancelables). Los de "una vez por turno" quedan marcados con una X roja hasta el inicio del turno de su dueño.
/// La lógica corre solo en el servidor (u offline); los clientes reflejan el estado por red.
/// </summary>
public partial class GameManager
{
    /// <summary>Servidor: un jugador recibió un objeto nuevo (Trinket). Se replica a los clientes.</summary>
    public event Action<PlayerData, CardData> OnItemGained;
    /// <summary>Todos los procesos: la lista de objetos de un jugador cambió (refresca su tablero).</summary>
    public event Action<PlayerData> OnItemsChanged;
    /// <summary>Servidor: la marca "ya usado este turno" (X roja) de un objeto cambió.</summary>
    public event Action<PlayerData, CardData> OnItemTriggerSpentChanged;
    /// <summary>Servidor: se abre (true) o cierra (false) una consulta Sí/No sobre una carta (Golden Horseshoe).</summary>
    public event Action<PlayerData, CardData, bool> OnCardDecisionChanged;

    /// <summary>Datos del suceso que está resolviendo el eslabón Trigger actual (cantidad de monedas...).</summary>
    public TriggerContext CurrentTrigger { get; private set; }

    private int _suppressCoinTriggers;
    private int _replacementEpoch; // sube al abortar el turno: invalida los reemplazos (daño/muerte/monedas) que seguían esperando su tirada
    private int _noCoinReplacement; // >0 mientras se otorga la cantidad final de un reemplazo (evita reemplazar dos veces)

    // ---------------------------------------------------------------- Loot -> objeto

    /// <summary>Un Trinket (Loot no de un solo uso) resuelto: entra al tablero del jugador como objeto.</summary>
    internal void GrantLootAsItem(PlayerData player, CardData card)
    {
        if (player == null || card == null) return;
        card.triggerSpent = false;
        if (card.isPassive) player.passiveItems.Add(card);
        else player.activeItems.Add(card);
        OnItemGained?.Invoke(player, card);
        OnTrinketGained?.Invoke(player, card);
        OnItemsChanged?.Invoke(player);
    }

    /// <summary>Todos los procesos: un Trinket pasó al tablero como objeto (sonido).</summary>
    public event Action<PlayerData, CardData> OnTrinketGained;

    /// <summary>Cliente: sus objetos se corrigieron con los del servidor; se redibuja el tablero.</summary>
    internal void Network_MirrorItemsResynced(PlayerData player)
    {
        if (player == null) return;
        OnItemsChanged?.Invoke(player);
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(player.playerId, out var board) && board != null) board.ForceRefreshItems();
    }

    internal void Network_MirrorItemGained(PlayerData player, CardData card)
    {
        if (player == null || card == null) return;
        var list = card.isPassive ? player.passiveItems : player.activeItems;
        if (!list.Exists(c => c != null && c.cardId == card.cardId && ReferenceEquals(c, card))) list.Add(card);
        OnTrinketGained?.Invoke(player, card);
        OnItemsChanged?.Invoke(player);
    }

    internal void Network_MirrorTriggerSpent(PlayerData player, int cardId, bool spent)
    {
        if (player == null) return;
        // Con dos copias iguales, se marca la primera que no tenga ya ese estado
        CardData target = null;
        foreach (var c in player.passiveItems)
            if (c != null && c.cardId == cardId && c.triggerSpent != spent) { target = c; break; }
        if (target == null) return;
        target.triggerSpent = spent;
        OnItemsChanged?.Invoke(player);
    }

    // ---------------------------------------------------------------- Disparadores

    /// <summary>
    /// Servidor: ocurrió 'ev' para 'subject'. Cada efecto pasivo coincidente de sus objetos entra en la cadena (encima de lo que haya).
    /// Devuelve true si apiló algo.
    /// </summary>
    /// <summary>FireTrigger: si no es null, solo cuentan estos objetos (los que el jugador tenía antes de un golpe que mató y dio recompensas).</summary>
    private HashSet<CardData> _triggerOnlyItems;

    private static HashSet<CardData> ItemsSnapshot(PlayerData p)
    {
        var s = new HashSet<CardData>();
        if (p == null) return s;
        if (p.passiveItems != null) foreach (var c in p.passiveItems) if (c != null) s.Add(c);
        if (p.activeItems != null) foreach (var c in p.activeItems) if (c != null) s.Add(c);
        return s;
    }

    /// <summary>"Al causar daño de combate" contando solo los objetos que tenía al golpear.</summary>
    private void FireCombatDamageTrigger(PlayerData p, HashSet<CardData> ownedBefore)
    {
        _triggerOnlyItems = ownedBefore;
        try { FireTrigger(TriggerEvent.OnDealCombatDamage, p); }
        finally { _triggerOnlyItems = null; }
    }

    internal bool FireTrigger(TriggerEvent ev, PlayerData subject, TriggerContext ctx = null, bool onlyReplacing = false, bool pushNewestFirst = false)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || subject == null || subject.passiveItems == null) return false;
        bool any = false;
        BeginChainBatch();
        try
        {
            var ordered = new List<CardData>(subject.passiveItems);
            if (subject.activeItems != null)
                foreach (var ai in subject.activeItems) if (ai != null && ai.passiveTriggers != null && ai.passiveTriggers.Count > 0 && !ordered.Contains(ai)) ordered.Add(ai); // objetos ACTIVOS con disparadores (The Curse, Forever Alone)
            if (pushNewestFirst) ordered.Reverse(); // la cadena resuelve el último apilado primero: así resuelve primero el objeto más antiguo
            foreach (var item in ordered)
            {
                if (item == null || item.passiveTriggers == null) continue;
                if (_triggerCursesOnly && !IsCurse(item)) continue;
                if (_triggerOnlyItems != null && !_triggerOnlyItems.Contains(item)) continue; // objetos ganados con la recompensa del golpe: no estaban al causarlo
                foreach (var trig in item.passiveTriggers)
                {
                    if (trig == null || trig.trigger != ev || trig.effects == null || trig.effects.Count == 0) continue;
                    if (item.silenced) continue; // Dead Weight: silenciado, no se dispara
                    if (trig.replacesGain != onlyReplacing) continue; // los reemplazos van por TryBeginCoinReplacement; los demás, por el camino normal
                    if (IsInstantRollBuff(trig)) continue; // bufo de dado (Bum-Bo!): se suma al instante al tirar (TakeInstantAttackRollBuffs), no entra en la cadena
                    if (trig.onlyOnOwnTurn && subject != GetCurrentPlayer()) continue;
                    if (trig.oncePerTurn && item.triggerSpent) continue;
                    if (trig.minCounters > 0 && item.counters < trig.minCounters) continue; // Bum-Bo!: aún no llega a ese nivel
                    if (trig.rollValueFilter > 0 && (ctx == null || ctx.amount != trig.rollValueFilter)) continue; // Cheese Grater (6), Charged Baby (2)
                    if (trig.attackRollOnly && (ctx == null || !ctx.isAttackRoll)) continue;
                    if (trig.onlyOwnRolls && (ctx == null || ctx.roller != subject)) continue; // Ipecac: "cada vez que REALICES..."
                    // "Cada vez que recibas daño": se activa aunque el daño te mate (antes solo los marcados evenIfLethal)
                    bool canTrigger = true;
                    foreach (var fx in trig.effects) if (fx != null && !fx.CanTriggerWith(this, subject, ctx)) { canTrigger = false; break; }
                    if (!canTrigger) continue; // nada sobre qué actuar (Brimstone sin otro jugador vivo): no entra en la cadena
                    if (item.isReady && trig.effects.TrueForAll(fx => fx == null || fx is RechargeSelfEffect)) continue; // Forever Alone ya recargado: nada que hacer, no entra en la cadena
                    if (item.isReady && item.rechargeOnlyBySelf && ev == TriggerEvent.OnEndOfTurn) continue; // Spindown Dice ya cargado: no tira para recargarse
                    if (trig.oncePerTurn) SetTriggerSpent(subject, item, true);

                    var captured = trig;
                    var capturedItem = item;
                    var context = ctx ?? new TriggerContext();
                    var link = new ChainLink
                    {
                        kind = ChainLinkKind.Trigger, owner = subject, card = item,
                        label = string.IsNullOrEmpty(trig.description) ? item.cardName : trig.description
                    };
                    link.resolve = () =>
                    {
                        var prev = CurrentTrigger;
                        CurrentTrigger = context;
                        _suppressCoinTriggers++;
                        try
                        {
                            foreach (var fx in captured.effects) fx?.Execute(subject, capturedItem, this, null);
                        }
                        finally
                        {
                            _suppressCoinTriggers = Mathf.Max(0, _suppressCoinTriggers - 1);
                            CurrentTrigger = prev;
                        }
                        return true;
                    };
                    Debug.Log($"[Trigger][DIAG] {ev}: {subject.playerName}#{subject.playerId} apila '{item.cardName}' (tirada/cantidad={ctx?.amount}, quien tiró={ctx?.roller?.playerName})");
                    PushChainLink(link);
                    any = true;
                }
            }
        }
        finally { EndChainBatch(); }
        return any;
    }

    /// <summary>"+N a tu primera tirada de ataque" (Bum-Bo!): es un bufo que ya tenías antes de tirar, así que no va a la cadena: se suma al instante.</summary>
    internal static bool IsInstantRollBuff(PassiveTrigger t) =>
        t != null && (t.trigger == TriggerEvent.OnAttackRoll || t.trigger == TriggerEvent.OnOwnRoll) && t.effects != null && t.effects.Count > 0 && t.effects.TrueForAll(e => e is AddToRollEffect);

    /// <summary>Servidor: suma (y gasta) los bufos de dado de los objetos de 'roller' para esta tirada de ataque.</summary>
    private int TakeInstantRollBuffs(PlayerData roller, bool attackRoll)
    {
        if (roller == null || NetworkPrototypeHelper.IsRemoteClient) return 0;
        int sum = 0;
        foreach (var item in new List<CardData>(OwnedItems(roller)))
        {
            if (item.passiveTriggers == null) continue;
            foreach (var t in item.passiveTriggers)
            {
                if (!IsInstantRollBuff(t)) continue;
                if (t.trigger == TriggerEvent.OnAttackRoll && !attackRoll) continue; // Bum-Bo!: solo tiradas de ataque; Cancer (OnOwnRoll): cualquiera
                if (t.onlyOnOwnTurn && roller != GetCurrentPlayer()) continue;
                if (t.oncePerTurn && item.triggerSpent) continue;
                if (t.minCounters > 0 && item.counters < t.minCounters) continue;
                foreach (var e in t.effects) if (e is AddToRollEffect a) sum += a.delta;
                if (t.oncePerTurn) SetTriggerSpent(roller, item, true);
                OnPassiveItemTriggered?.Invoke(roller, item);
            }
        }
        if (sum != 0) OnPlayerLootStateChanged?.Invoke(roller); // el indicador de dado del bufo se quita
        return sum;
    }

    private void SetTriggerSpent(PlayerData owner, CardData item, bool spent)
    {
        if (item == null || item.triggerSpent == spent) return;
        item.triggerSpent = spent;
        OnItemTriggerSpentChanged?.Invoke(owner, item);
        OnItemsChanged?.Invoke(owner);
    }

    /// <summary>Al empezar cualquier turno, los objetos de "una vez por turno" de 'p' vuelven a estar disponibles (la X roja se quita).</summary>
    private void ResetTurnTriggers(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var item in p.passiveItems) if (item != null && item.triggerSpent) SetTriggerSpent(p, item, false);
        foreach (var item in p.activeItems) if (item != null && item.triggerSpent) SetTriggerSpent(p, item, false);
    }

    /// <summary>+N de ataque que solo vale para la tirada de ataque en curso (Curved Horn). Devuelve false si no hay tirada de combate.</summary>
    public bool AddAttackForCurrentRoll(int amount, PlayerData roller = null)
    {
        if (TryAddGusHelperAttack(roller, amount)) return true; // Gus: el Curved Horn de un unido es para SU tirada
        if (!(isInCombat && combatIsRolling) && !_pvpRolling) return false;
        combatRollAttackBonus += amount;
        // Indicador (espada roja +X) mientras el bonus siga sin gastarse
        var owner = _pvpRolling ? GetCurrentPlayer() : combatPlayer;
        if (owner != null)
        {
            _rollAttackShownOwner = owner;
            _rollAttackShown += amount;
            owner.tempAttackBonus += amount;
            OnPlayerLootStateChanged?.Invoke(owner);
        }
        return true;
    }

    private PlayerData _rollAttackShownOwner;
    private int _rollAttackShown;

    /// <summary>Gasta el +ataque de la tirada (Curved Horn) y quita su indicador.</summary>
    private void ClearRollAttackBonus()
    {
        combatRollAttackBonus = 0;
        if (_rollAttackShownOwner != null && _rollAttackShown != 0)
        {
            _rollAttackShownOwner.tempAttackBonus -= _rollAttackShown;
            OnPlayerLootStateChanged?.Invoke(_rollAttackShownOwner);
        }
        _rollAttackShownOwner = null;
        _rollAttackShown = 0;
    }

    /// <summary>Ganancia de monedas que NO vuelve a disparar triggers (la usan los propios efectos de trinkets).</summary>
    internal void GainCoinsNoTrigger(PlayerData player, int amount)
    {
        _suppressCoinTriggers++;
        try { ChangePlayerCoins(player, amount); }
        finally { _suppressCoinTriggers = Mathf.Max(0, _suppressCoinTriggers - 1); }
    }

    /// <summary>
    /// "En lugar de ganar X": si 'player' tiene un objeto con un reemplazo de ganancia listo (Poker Chip), la ganancia se RETIENE y el
    /// efecto del objeto entra en la cadena; al resolver, decide la cantidad final y la otorga de una sola vez (ctx.applyGain).
    /// Devuelve true si retuvo la ganancia (ChangePlayerCoins debe salir sin aplicarla).
    /// </summary>
    private bool TryBeginCoinReplacement(PlayerData player, int amount)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || player == null || amount <= 0 || _suppressCoinTriggers > 0 || _noCoinReplacement > 0) return false;
        bool eligible = false;
        foreach (var item in player.passiveItems)
        {
            if (item == null || item.passiveTriggers == null) continue;
            foreach (var t in item.passiveTriggers)
            {
                if (t == null || !t.replacesGain || t.trigger != TriggerEvent.OnGainCoins) continue;
                if (t.oncePerTurn && item.triggerSpent) continue;
                if (t.onlyOnOwnTurn && player != GetCurrentPlayer()) continue;
                eligible = true;
            }
        }
        if (!eligible) return false;

        // Origen de la animación de monedas: se conserva para cuando se otorgue la cantidad final
        Vector2? startPos = pendingCoinAnimStartScreenPos;
        pendingCoinAnimStartScreenPos = null;
        pendingCoinShouldDelay = false;
        // Si la carta que da las monedas aún vuela al descarte, esa espera ya no aplica a la ganancia final
        pendingCoinWaitForDiscard = false;
        pendingCoinPlayer = null;
        pendingCoinAmount = 0;

        int epoch = _replacementEpoch;
        bool applied = false;
        var ctx = new TriggerContext { amount = amount };
        ctx.applyGain = final =>
        {
            if (applied) return;
            applied = true;
            if (epoch != _replacementEpoch) return; // abortado (The Fool): la ganancia retenida se pierde
            pendingCoinAnimStartScreenPos = startPos;
            if (final <= 0) return;
            _noCoinReplacement++;
            try { ChangePlayerCoins(player, final); }
            finally { _noCoinReplacement = Mathf.Max(0, _noCoinReplacement - 1); }
        };
        if (!FireTrigger(TriggerEvent.OnGainCoins, player, ctx, onlyReplacing: true))
        {
            ctx.applyGain(amount); // no se pudo apilar: se otorga la ganancia original
            return true;
        }
        StartCoroutine(ApplyReplacedGainFallback(ctx, amount, 150f));
        return true;
    }

    /// <summary>Red de seguridad: si el reemplazo nunca llegó a decidir (error, desconexión), se otorga la ganancia original.</summary>
    private IEnumerator ApplyReplacedGainFallback(TriggerContext ctx, int originalAmount, float seconds)
    {
        yield return new WaitForSeconds(seconds);
        ctx.applyGain?.Invoke(originalAmount); // no hace nada si ya se aplicó
    }

    /// <summary>ChangePlayerCoins llama a esto tras ganar monedas.</summary>
    private void FireCoinGainTrigger(PlayerData player, int amount)
    {
        if (amount <= 0 || _suppressCoinTriggers > 0) return;
        FireTrigger(TriggerEvent.OnGainCoins, player, new TriggerContext { amount = amount });
        FireMagnet(player); // Magnet: le debe dar 1¢ al dueño
    }

    /// <summary>
    /// Efectos de "al inicio del turno" (Trinkets como Golden Horseshoe, habitación activa): se ponen en la cadena DESPUÉS de que el
    /// jugador activo lootee su carta de inicio de turno (fin de la animación de robo).
    /// </summary>
    private IEnumerator StartOfTurnEffectsRoutine(PlayerData player)
    {
        float waited = 0f;
        // Fase de robo terminada (ya en Acción), sin animación de robo en curso y sin cadena abierta
        while (waited < 20f && (currentPhase == GamePhase.Start || currentPhase == GamePhase.Draw || isDrawing || Chain.IsRunning))
        {
            waited += GameClock.DeltaTime;
            yield return null;
        }
        yield return new WaitForSeconds(0.35f); // la carta recién robada ya está en la mano
        if (GetCurrentPlayer() != player || currentPhase == GamePhase.End) yield break; // el turno ya cambió
        // Orden de resolución: primero los objetos con efecto de inicio de turno (el más antiguo primero), luego la habitación.
        // La cadena resuelve LIFO, así que se apila la habitación primero y los objetos después (del más nuevo al más antiguo).
        BeginChainBatch();
        try
        {
            ProcessRoomTurnStart();
            FireTrigger(TriggerEvent.OnStartOfTurn, player, null, false, pushNewestFirst: true);
            PushGlitchLink(player, false); // Glitch: habilidades de un objeto de la tienda hasta el final del turno
            PushHeavyHeadRecharge(player); // Heavy Is the Head: el paso de recarga va primero (la cadena es LIFO)
        }
        finally { EndChainBatch(); }
    }

    // ---------------------------------------------------------------- Consulta Sí/No sobre una carta (Golden Horseshoe)

    private class CardDecision
    {
        public PlayerData player;
        public CardData card;
        public Action<bool> onAnswer;
        public float deadline;
        public int kind; // 0 = Sí/No sobre una carta (Horseshoe/Cain's Eye), 1 = objeto a recargar, 2 = objeto a donar, 3 = jugador (Brimstone), 4 = opciones de texto (Dagaz, Magician), 5 = jugador (Dagaz)
        public List<CardData> options; // solo en selecciones de cartas
        public List<PlayerData> playerOptions; // solo en selecciones de jugador (kind 3)
        public List<KeyValuePair<PlayerData, CardData>> itemOptions; // selecciones de objeto EN EL TABLERO (kinds 1 y 2): (dueño, objeto)
        public Action<int> onPick;     // solo en selecciones: índice elegido, o -1 si no elige ninguna
        public int choiceCountCache;
        public int swapTheirCount; // kind 14 (Incubus): las primeras N opciones son las del otro jugador, el resto las propias
        public int choiceSetId, choiceExtra; // kind 4: conjunto de opciones de texto (ver BuildChoiceSet)
        public List<int> shopSlotOptions; // The Devil: slots de la tienda elegibles (van después de itemOptions)
    }
    private CardDecision _cardDecision;
    private const float CardDecisionTimeoutSeconds = GameClock.NoLimit;

    public bool IsCardDecisionOpen => _cardDecision != null;
    public PlayerData CardDecisionPlayer => _cardDecision != null ? _cardDecision.player : null;
    public CardData CardDecisionCard => _cardDecision != null ? _cardDecision.card : null;
    public int CardDecisionKind => _cardDecision != null ? _cardDecision.kind : 0;

    /// <summary>Servidor/offline: pregunta a 'player' (Sí/No) viendo 'card'. La cadena espera la respuesta.</summary>
    internal void BeginCardDecision(PlayerData player, CardData card, Action<bool> onAnswer, int kind = 0)
    {
        if (player == null || card == null) { onAnswer?.Invoke(false); return; }
        _cardDecision = new CardDecision { player = player, card = card, onAnswer = onAnswer, kind = kind, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(player, card, true);
        ShowCardDecisionLocal(player, card, kind);
    }

    /// <summary>Servidor/offline: 'player' elige UNA de 'options' (o ninguna). Los demás esperan; la cadena también.</summary>
    /// <summary>Incubus: un solo panel doble. La respuesta codifica (iArriba * 100 + iAbajo); -1 = no intercambiar.</summary>
    internal void BeginSwapPick(PlayerData player, List<CardData> theirs, List<CardData> mine, Action<int> onPick)
    {
        if (player == null || theirs == null || mine == null || theirs.Count == 0 || mine.Count == 0) { onPick?.Invoke(-1); return; }
        var all = new List<CardData>(theirs); all.AddRange(mine);
        _cardDecision = new CardDecision { player = player, card = all[0], options = all, onPick = onPick, kind = 14, swapTheirCount = theirs.Count, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(player, all[0], true);
        ShowCardDecisionLocal(player, all[0], 14, all, null, null, new[] { theirs.Count });
    }

    /// <summary>Guppy's Head: 'receiver' elige a OTRO jugador con cartas en la mano (en su tablero); ese jugador le da una carta.</summary>
    internal void BeginGuppysHead(PlayerData receiver)
    {
        if (receiver == null) return;
        var options = new List<PlayerData>();
        foreach (var p in players) if (p != null && p != receiver && p.health > 0 && p.hand != null && p.hand.Count > 0) options.Add(p);
        if (options.Count == 0) return;
        BeginPlayerPick(receiver, options, i => { if (i >= 0 && i < options.Count) BeginGiveChosenLoot(receiver, options[i]); }, 18);
    }

    /// <summary>'giver' elige en su abanico la carta de Loot que da a 'receiver' (si solo tiene una, se da sin preguntar); vuela de mano a mano.</summary>
    internal void BeginGiveChosenLoot(PlayerData receiver, PlayerData giver)
    {
        if (receiver == null || giver == null || receiver == giver || giver.hand == null || giver.hand.Count == 0) return;
        StartCoroutine(Busy(GiveChosenLootRoutine(receiver, giver)));
    }

    private IEnumerator GiveChosenLootRoutine(PlayerData receiver, PlayerData giver, int promptKind = 3)
    {
        CardData c = null;
        if (giver.hand.Count == 1) c = giver.hand[0];
        else yield return PickHandCardRoutine(giver, promptKind, x => c = x);
        if (c == null || !giver.hand.Contains(c))
        {
            if (giver.hand.Count == 0) yield break;
            c = giver.hand[UnityEngine.Random.Range(0, giver.hand.Count)]; // sin respuesta: una al azar (dar es obligatorio)
        }
        yield return StealRandomLootRoutine(receiver, giver, c);
    }

    internal void BeginCardPick(PlayerData player, List<CardData> options, Action<int> onPick, int kind = 1)
    {
        if (player == null || options == null || options.Count == 0) { onPick?.Invoke(-1); return; }
        _cardDecision = new CardDecision { player = player, card = options[0], options = options, onPick = onPick, kind = kind, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(player, options[0], true);
        ShowCardDecisionLocal(player, options[0], kind, options);
    }

    // Codificación de una opción de objeto para la red: (dueño, n-ésima copia de ese cardId entre sus objetos, cardId)
    private int EncodeItemOption(PlayerData owner, CardData card)
    {
        int occ = 0;
        foreach (var c in owner.activeItems) { if (ReferenceEquals(c, card)) return ((owner.playerId * 16) + occ) * 100000 + card.cardId; if (c != null && c.cardId == card.cardId) occ++; }
        foreach (var c in owner.passiveItems) { if (ReferenceEquals(c, card)) return ((owner.playerId * 16) + occ) * 100000 + card.cardId; if (c != null && c.cardId == card.cardId) occ++; }
        return -1;
    }

    internal KeyValuePair<PlayerData, CardData> DecodeItemOption(int code)
    {
        if (code < 0) return default;
        int cardId = code % 100000;
        int rest = code / 100000;
        int occ = rest % 16, ownerId = rest / 16;
        var owner = GetPlayer(ownerId);
        if (owner == null) return default;
        int seen = 0;
        foreach (var c in owner.activeItems) if (c != null && c.cardId == cardId) { if (seen++ == occ) return new KeyValuePair<PlayerData, CardData>(owner, c); }
        foreach (var c in owner.passiveItems) if (c != null && c.cardId == cardId) { if (seen++ == occ) return new KeyValuePair<PlayerData, CardData>(owner, c); }
        return default;
    }

    /// <summary>Servidor/offline: 'chooser' elige UN objeto directamente en los tableros (o ninguno). Los demás esperan; la cadena también.</summary>
    internal void BeginItemPick(PlayerData chooser, List<KeyValuePair<PlayerData, CardData>> options, Action<int> onPick, int kind)
    {
        if (chooser == null || options == null || options.Count == 0) { onPick?.Invoke(-1); return; }
        _cardDecision = new CardDecision { player = chooser, card = options[0].Value, itemOptions = options, onPick = onPick, kind = kind, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(chooser, options[0].Value, true);
        ShowCardDecisionLocal(chooser, options[0].Value, kind, null, null, options);
    }

    // ---- Opciones de texto (kind 4): el servidor solo manda (conjunto, extra); cada cliente arma los textos
    internal const int ChoiceSetDagaz = 1, ChoiceSetNumber = 2, ChoiceSetDeck = 3, ChoiceSetDiscard = 4, ChoiceSetDevilDeal = 5, ChoiceSetHangedDeck = 8;

    internal static void BuildChoiceSet(int setId, int extra, out string title, out string[] labels, out bool[] enabled, out string waitText)
    {
        if (setId == ChoiceSetNumber)
        {
            int n = Mathf.Clamp(extra, 2, 20);
            title = "The Magician\n<size=60%>Elige el resultado de la tirada</size>";
            labels = new string[n]; enabled = new bool[n];
            for (int i = 0; i < n; i++) { labels[i] = (i + 1).ToString(); enabled[i] = true; }
            waitText = "está eligiendo el resultado de la tirada...";
            return;
        }
        if (setId == ChoiceSetDeck || setId == ChoiceSetDiscard)
        {
            bool disc = setId == ChoiceSetDiscard;
            string[] names = { "Loot", "Tesoros", "Monstruos", "Habitaciones" };
            labels = new string[names.Length]; enabled = new bool[names.Length];
            for (int i = 0; i < names.Length; i++) { labels[i] = (disc ? "Descarte de " : "Mazo de ") + names[i]; enabled[i] = !disc || DiscardHasCards(i); } // un descarte vacío no se puede elegir
            if (disc) { title = "The Curse\n<size=60%>Elige un descarte: su carta de la cima vuelve a la cima de su mazo</size>"; waitText = "está eligiendo un descarte..."; }
            else if (extra == 1) { title = "Mirar un mazo\n<size=60%>Elige un mazo: mira la carta de su cima</size>"; waitText = "está eligiendo un mazo para mirar..."; } // Forever Alone, Fruitcake...
            else if (extra == 3) { title = "Sack Head\n<size=60%>Elige un mazo: mira la carta de su cima</size>"; waitText = "está eligiendo un mazo para mirar (Sack Head)..."; }
            else if (extra == 5) { title = "Holy Bony\n<size=60%>Puedes elegir un mazo: mira sus 3 cartas de la cima y ponlas en cualquier orden</size>"; waitText = "está eligiendo un mazo para ordenar (Holy Bony)..."; }
            else if (extra == 4) { title = "Smart Fly\n<size=60%>Elige un mazo: mira la carta de su cima</size>"; waitText = "está eligiendo un mazo para mirar (Smart Fly)..."; }
            else if (extra == 2) { title = "Cheese Grater\n<size=60%>Elige un mazo: revela la carta de su cima</size>"; waitText = "está eligiendo un mazo para revelar su cima (Cheese Grater)..."; }
            else { title = "The Curse\n<size=60%>Elige un mazo: su carta de la cima va al descarte</size>"; waitText = "está eligiendo un mazo..."; }
            return;
        }
        if (setId == ChoiceSetVoid)
        {
            title = "Void\n<size=60%>¿Qué pones en el descarte?</size>";
            labels = new[] { "Un monstruo", "Un objeto de la tienda" }; enabled = new[] { (extra & 1) != 0, (extra & 2) != 0 };
            waitText = "está eligiendo qué poner en el descarte (Void)...";
            return;
        }
        if (setId == ChoiceSetRestock)
        {
            title = "Restock Machine\n<size=60%>Pon en el descarte cada objeto de la tienda o cada monstruo que no esté siendo atacado</size>";
            labels = new[] { "Objetos de la tienda", "Monstruos" }; enabled = new[] { true, true };
            waitText = "está eligiendo qué reponer (Restock Machine)...";
            return;
        }
        if (setId == ChoiceSetSacredHeart)
        {
            title = "Sacred Heart\n<size=60%>Sacaste un 1: ¿lo cambias a un 6?</size>";
            labels = new[] { "Dejar el 1", "Cambiar a 6" }; enabled = new[] { true, true };
            waitText = "está decidiendo si cambia su 1 por un 6 (Sacred Heart)...";
            return;
        }
        if (setId == ChoiceSetRollPick)
        {
            var names = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                int code = (extra >> (6 * i)) & 63;
                int val = code & 7;
                if (val == 0) break;
                var pl = Instance != null ? Instance.GetPlayer(code >> 3) : null;
                names.Add($"{(pl != null ? pl.playerName : "Jugador")}: {val}");
            }
            if (names.Count == 0) names.Add("Tirada");
            title = "Varias tiradas en la cadena\n<size=60%>Elige a qué tirada afecta el efecto</size>";
            labels = names.ToArray(); enabled = new bool[labels.Length];
            for (int i = 0; i < enabled.Length; i++) enabled[i] = true;
            waitText = "está eligiendo a qué tirada afecta su efecto...";
            return;
        }
        if (setId == ChoiceSetGodhead)
        {
            title = "Godhead\n<size=60%>Cambia el resultado de la tirada a 1 o a 6</size>";
            labels = new[] { "1", "6" }; enabled = new[] { true, true };
            waitText = "está cambiando el resultado de la tirada (Godhead)...";
            return;
        }
        if (setId == ChoiceSetGoatHead)
        {
            int n = Mathf.Clamp(extra, 0, 30);
            title = "Goat Head\n<size=60%>¿Cuántas cartas de Loot descartas? Luego looteas esa cantidad</size>";
            labels = new string[n + 1]; enabled = new bool[n + 1];
            for (int i = 0; i <= n; i++) { labels[i] = i == 0 ? "Ninguna" : i.ToString(); enabled[i] = true; }
            waitText = "está eligiendo cuántas cartas descartar (Goat Head)...";
            return;
        }
        if (setId == ChoiceSetRollUpTo)
        {
            bool plus = (extra & 1) != 0;
            int max = Mathf.Clamp(extra >> 1, 1, 6);
            title = plus ? "Añade a la tirada\n<size=60%>¿Cuánto sumas?</size>" : "Resta a la tirada\n<size=60%>¿Cuánto restas?</size>";
            labels = new string[max]; enabled = new bool[max];
            for (int i = 0; i < max; i++) { labels[i] = (plus ? "+" : "-") + (i + 1); enabled[i] = true; }
            waitText = plus ? "está eligiendo cuánto sumar a la tirada..." : "está eligiendo cuánto restar a la tirada...";
            return;
        }
        if (setId == ChoiceSetFlush)
        {
            title = "Flush!\n<size=60%>¿Qué mandas al fondo de su mazo?</size>";
            labels = new[] { "Monstruos", "Tienda" }; // monstruos no atacados / objetos de la tienda, al fondo de su mazo
            enabled = new[] { (extra & 1) != 0, (extra & 2) != 0 };
            waitText = "está eligiendo qué tirar por el retrete (Flush!)...";
            return;
        }
        if (setId == ChoiceSetHangedDeck)
        {
            string[] hn = { "Mazo de Loot", "Mazo de Tesoros", "Mazo de Monstruos", "Mazo de Habitaciones" };
            labels = hn; enabled = new bool[hn.Length];
            for (int i = 0; i < hn.Length; i++) enabled[i] = (extra & (1 << i)) != 0; // extra: máscara de mazos que aún no se miraron
            title = "The Hanged Man\n<size=60%>Elige qué mazo mirar</size>";
            waitText = "está eligiendo qué mazo mirar (The Hanged Man)...";
            return;
        }
        if (setId == ChoiceSetCrystalBall)
        {
            title = "Crystal Ball\n<size=60%>Elige un número: si la próxima tirada es ese número, lootea 3</size>";
            labels = new string[6]; enabled = new bool[6];
            for (int i = 0; i < 6; i++) { labels[i] = (i + 1).ToString(); enabled[i] = true; }
            waitText = "está eligiendo un número (Crystal Ball)...";
            return;
        }
        if (setId == ChoiceSetGimpy)
        {
            title = "Gimpy\n<size=60%>Recibiste daño: elige uno</size>";
            labels = new[] { "Gana 2¢", "Lootea 1, luego descarta una carta de Loot", "+2 de ataque hasta el final del turno" };
            enabled = new[] { true, true, true };
            waitText = "está eligiendo el efecto de Gimpy...";
            return;
        }
        if (setId == ChoiceSetBible)
        {
            title = "The Bible\n<size=60%>Elige uno</size>";
            labels = new[] { "Destruir una maldición", "Cancelar tu ataque", "Matar a Mom! / Mom's Heart! / It Lives!" };
            enabled = new bool[3];
            for (int i = 0; i < 3; i++) enabled[i] = (extra & (1 << i)) != 0;
            waitText = "está eligiendo qué hacer con The Bible...";
            return;
        }
        if (setId == ChoiceSetChaosCard)
        {
            title = "Chaos Card\n<size=60%>Elige uno</size>";
            labels = new[] { "Matar a un jugador", "Matar a un monstruo", "Destruir un objeto", "Destruir un alma" };
            enabled = new bool[4];
            for (int i = 0; i < 4; i++) enabled[i] = (extra & (1 << i)) != 0;
            waitText = "está eligiendo qué hacer con Chaos Card...";
            return;
        }
        if (setId == ChoiceSetRedCandleNumber)
        {
            title = "Red Candle\n<size=60%>Elige un número: cada vez que salga este turno, causa 1 de daño</size>";
            labels = new string[6]; enabled = new bool[6];
            for (int i = 0; i < 6; i++) { labels[i] = (i + 1).ToString(); enabled[i] = true; }
            waitText = "está eligiendo un número (Red Candle)...";
            return;
        }
        if (setId == ChoiceSetWiz)
        {
            labels = new string[32]; enabled = new bool[32];
            for (int i = 0; i < 32; i++) { labels[i] = i < 16 ? $"Monstruo {i + 1}" : $"Jugador {i - 15}"; enabled[i] = (extra & (1 << i)) != 0; }
            title = "The Wiz\n<size=60%>Causa 1 de daño a otro monstruo o jugador</size>";
            waitText = "está eligiendo a quién causar 1 de daño (The Wiz)...";
            return;
        }
        if (setId == ChoiceSetMonsterOrPlayer || setId == ChoiceSetDaddyLongLegs || setId == ChoiceSetRubberCement || setId == ChoiceSetRedCandleHit || setId == ChoiceSetVirtues)
        {
            labels = new string[32]; enabled = new bool[32];
            for (int i = 0; i < 32; i++) { labels[i] = i < 16 ? $"Monstruo {i + 1}" : $"Jugador {i - 15}"; enabled[i] = (extra & (1 << i)) != 0; }
            title = "Elige un monstruo o un jugador";
            waitText = setId == ChoiceSetDaddyLongLegs ? "está eligiendo a quién causar 1 de daño (Daddy Long Legs)..."
                : setId == ChoiceSetRubberCement ? "está eligiendo a quién causar 1 de daño (Rubber Cement)..."
                : setId == ChoiceSetRedCandleHit ? "está eligiendo a quién causar 1 de daño (Red Candle)..."
                : setId == ChoiceSetVirtues ? "está eligiendo a quién causar 1 de daño (Book of Virtues)..." : "está eligiendo a quién causar 1 de daño (Bomb Bum)...";
            return;
        }
        if (setId == ChoiceSetPhd)
        {
            int v = (extra >> 4) & 31;
            title = $"P.H.D.\n<size=60%>Tu tirada es un {v}: ¿sumas o restas 1?</size>";
            labels = new[] { "+1", "-1", "No cambiar" };
            enabled = new[] { (extra & 1) != 0, (extra & 2) != 0, true };
            waitText = "está decidiendo si cambia su tirada (P.H.D.)...";
            return;
        }
        if (setId == ChoiceSetClassicRoller)
        {
            title = "Classic Roller\n<size=60%>Elige cuál de los 2 dados es el resultado</size>";
            labels = new string[2]; enabled = new bool[2];
            for (int i = 0; i < 2; i++) { labels[i] = ((extra >> (5 * i)) & 31).ToString(); enabled[i] = true; }
            waitText = "está eligiendo el resultado de la tirada (Classic Roller)...";
            return;
        }
        if (setId == ChoiceSetMutantSpider)
        {
            title = "Mutant Spider\n<size=60%>Elige el resultado de la tirada</size>";
            labels = new string[4]; enabled = new bool[4];
            for (int i = 0; i < 4; i++) { labels[i] = ((extra >> (5 * i)) & 31).ToString(); enabled[i] = true; }
            waitText = "está eligiendo el resultado de la tirada (Mutant Spider)...";
            return;
        }
        if (setId == ChoiceSetEyeShadow)
        {
            labels = new string[17]; enabled = new bool[17];
            for (int i = 0; i < 17; i++) { labels[i] = i < 16 ? $"Monstruo {i + 1}" : "Mazo de monstruos"; enabled[i] = (extra & (1 << i)) != 0; }
            title = "Mom's Eye Shadow\n<size=60%>Elige qué monstruo ataca</size>";
            waitText = "está eligiendo qué monstruo se ataca (Mom's Eye Shadow)...";
            return;
        }
        if (setId == ChoiceSetHemoMulti)
        {
            labels = new string[32]; enabled = new bool[32];
            for (int i = 0; i < 32; i++) { labels[i] = i < 16 ? $"Monstruo {i + 1}" : $"Jugador {i - 15}"; enabled[i] = (extra & (1 << i)) != 0; }
            title = "Hemoptysis: elige hasta 2 monstruos o jugadores";
            waitText = "está eligiendo a quiénes causar 1 de daño (Hemoptysis)...";
            return;
        }
        if (setId == ChoiceSetMonster || setId == ChoiceSetMonsterKill || setId == ChoiceSetMonsterManual || setId == ChoiceSetSpiderMod || setId == ChoiceSetD10 || setId == ChoiceSetPeep || setId == ChoiceSetVoidMonster || setId == ChoiceSetBossRush || setId == ChoiceSetSumptorium || setId == ChoiceSetHemoAttack || setId == ChoiceSetGello)
        {
            labels = new string[16]; enabled = new bool[16];
            for (int i = 0; i < 16; i++) { labels[i] = $"Monstruo {i + 1}"; enabled[i] = (extra & (1 << i)) != 0; } // extra: máscara de espacios de monstruo elegibles
            title = "Elige un monstruo";
            waitText = setId == ChoiceSetMonsterKill ? "está eligiendo qué monstruo matar..."
                : setId == ChoiceSetMonsterManual ? "está eligiendo qué monstruo hay que atacar (Monster Manual)..."
                : setId == ChoiceSetSpiderMod ? "está decidiendo si reemplaza un monstruo (Spider Mod)..."
                : setId == ChoiceSetD10 ? "está decidiendo en qué espacio de monstruos poner la carta..."
                : setId == ChoiceSetPeep ? "está decidiendo dónde poner The Bloat (Peep)..."
                : setId == ChoiceSetBossRush ? "está eligiendo en qué espacio poner el jefe (Boss Rush!)..."
                : setId == ChoiceSetVoidMonster ? "está eligiendo qué monstruo poner en el descarte (Void)..."
                : setId == ChoiceSetSumptorium ? "está eligiendo qué monstruo gana -1 al dado (Sumptorium)..."
                : setId == ChoiceSetHemoAttack ? "está eligiendo qué monstruo queda con 1 de ataque (Hemoptysis)..."
                : setId == ChoiceSetGello ? $"está eligiendo a qué monstruo causar {(extra >> 20) & 63} de daño (Gello)..." : "está eligiendo un monstruo...";
            return;
        }
        if (setId == ChoiceSetTemperance)
        {
            title = "Temperance\n<size=60%>Elige uno</size>";
            labels = new[] { "Recibe 1 de daño y gana 4¢", "Recibe 2 de daño y gana 8¢" };
            enabled = new[] { true, true };
            waitText = "está eligiendo una opción de Temperance...";
            return;
        }
        if (setId == ChoiceSetDevilSource)
        {
            title = "The Devil\n<size=60%>¿De dónde robas un objeto?</size>";
            labels = new[] { "De un jugador", "De la tienda" };
            enabled = new[] { true, true };
            waitText = "está eligiendo de dónde robar un objeto (The Devil)...";
            return;
        }
        if (setId == ChoiceSetDevilDeal)
        {
            title = "Devil Deal\n<size=60%>Elige uno</size>";
            labels = new[] { "Poner esto en el descarte", "Lootea 2. Recibe 1 de daño", "Recibe 2 de daño. Gana un objeto de Guppy del mazo de Tesoros" };
            enabled = new[] { true, true, true };
            waitText = "está decidiendo qué hacer con Devil Deal...";
            return;
        }
        title = "Dagaz\n<size=60%>Elige uno</size>";
        labels = new[] { "Destruir una maldición", "Prevenir 1 de daño a un jugador" };
        enabled = new[] { extra == 1, true }; // destruir una maldición solo si hay alguna en juego (extra = 1)
        waitText = "está eligiendo el modo de Dagaz...";
    }

    /// <summary>Servidor/offline: 'chooser' elige UNA opción de texto de un conjunto (ver BuildChoiceSet). Los demás esperan; la cadena también.</summary>
    internal void BeginChoice(PlayerData chooser, int setId, int extra, Action<int> onPick)
    {
        if (chooser == null) { onPick?.Invoke(-1); return; }
        BuildChoiceSet(setId, extra, out _, out var labels, out _, out _);
        _cardDecision = new CardDecision { player = chooser, card = null, onPick = onPick, kind = 4, choiceSetId = setId, choiceExtra = extra, options = null, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        _cardDecision.choiceCountCache = labels.Length;
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(chooser, null, true);
        ShowCardDecisionLocal(chooser, null, 4, null, null, null, new[] { setId, extra });
    }

    /// <summary>Servidor/offline: 'chooser' elige UNO de 'options' (jugadores vivos). Los demás esperan; la cadena también. onPick recibe el índice, o -1 si se agota el tiempo.</summary>
    internal void BeginPlayerPick(PlayerData chooser, List<PlayerData> options, Action<int> onPick, int kind = 3)
    {
        if (chooser == null || options == null || options.Count == 0) { onPick?.Invoke(-1); return; }
        _cardDecision = new CardDecision { player = chooser, card = null, playerOptions = options, onPick = onPick, kind = kind, deadline = GameClock.Now + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(chooser, null, true);
        ShowCardDecisionLocal(chooser, null, kind, null, options);
    }

    /// <summary>Servidor/offline: respuesta de una selección (índice en 'options', o -1).</summary>
    internal void AnswerCardPick(PlayerData p, int index)
    {
        var d = _cardDecision;
        if (d == null || d.player != p || d.onPick == null) return;
        _cardDecision = null;
        ResumeTurnTimer();
        OnCardDecisionChanged?.Invoke(d.player, d.card, false);
        CardDecisionPromptUI.Instance?.Hide();
        CardPreviewUI.CancelCopyPickIfActive();
        ItemBoardPicker.CancelIfActive();
        ShopMultiPicker.CancelIfActive();
        PlayerBoardPicker.CancelIfActive();
        DeckBoardPicker.CancelIfActive();
        DiscardPileBoardPicker.CancelIfActive();
        MonsterBoardPicker.CancelIfActive();
        MonsterOrDeckBoardPicker.CancelIfActive();
        MonsterOrPlayerBoardPicker.CancelIfActive();
        MultiMonsterOrPlayerPicker.CancelIfActive();
        ChainUI.CancelAmongSelectionIfActive();
        int count = d.kind == 4 ? d.choiceCountCache : d.itemOptions != null ? d.itemOptions.Count + (d.shopSlotOptions != null ? d.shopSlotOptions.Count : 0) : d.options != null ? d.options.Count : (d.playerOptions != null ? d.playerOptions.Count : 0);
        if (d.kind == KindRestock) { if (index < 0) index = -1; } // máscara de bits de los espacios elegidos
        else if (d.kind == 14) { int ti = index / 100, mi = index % 100; if (index < 0 || ti >= d.swapTheirCount || mi >= d.options.Count - d.swapTheirCount) index = -1; }
        else if (d.kind == KindPlaceboAbility) { } // índice de habilidad de la carta copiada: lo valida onPick
        else if (index < 0 || index >= count) index = -1;
        if (index >= 0 && d.kind == 4) { BuildChoiceSet(d.choiceSetId, d.choiceExtra, out _, out _, out var en, out _); if (!en[index]) index = -1; } // una opción en gris no se puede elegir
        try { d.onPick(index); }
        catch (Exception ex) { Debug.LogError($"[Trinket] Error al responder la selección: {ex}"); }
    }

    /// <summary>Respuesta con varias opciones en orden (We Need To Go Deeper!). El callback la lee con TakePickListAnswer().</summary>
    private int[] _pickListAnswer;
    internal void AnswerCardPickList(PlayerData p, int[] order)
    {
        var d = _cardDecision;
        if (d == null || d.player != p) return;
        _pickListAnswer = order ?? Array.Empty<int>();
        AnswerCardPick(p, _pickListAnswer.Length > 0 ? 0 : -1);
    }
    internal int[] TakePickListAnswer() { var a = _pickListAnswer; _pickListAnswer = null; return a; }

    public void RequestAnswerCardPickList(int[] order)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.AnswerCardPickListServerRpc(order ?? Array.Empty<int>());
        else if (_cardDecision != null) AnswerCardPickList(_cardDecision.player, order);
    }

    public void RequestAnswerCardPick(int index)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.AnswerCardPickServerRpc(index);
        else if (_cardDecision != null) AnswerCardPick(_cardDecision.player, index);
    }

    /// <summary>Ids de las opciones de la selección abierta (para replicarlas al cliente dueño).</summary>
    public int[] CardDecisionOptionIds
    {
        get
        {
            if (_cardDecision == null) return Array.Empty<int>();
            if (_cardDecision.kind == 4) return new[] { _cardDecision.choiceSetId, _cardDecision.choiceExtra };
            if (_cardDecision.kind == KindPlaceboAbility) return new[] { _cardDecision.choiceExtra }; // máscara de habilidades elegibles
            if (_cardDecision.itemOptions != null)
            {
                int shopN = _cardDecision.shopSlotOptions != null ? _cardDecision.shopSlotOptions.Count : 0;
                var iids = new int[_cardDecision.itemOptions.Count + shopN];
                for (int i = 0; i < _cardDecision.itemOptions.Count; i++) iids[i] = EncodeItemOption(_cardDecision.itemOptions[i].Key, _cardDecision.itemOptions[i].Value);
                for (int i = 0; i < shopN; i++) iids[_cardDecision.itemOptions.Count + i] = EncodeShopOption(_cardDecision.shopSlotOptions[i]);
                return iids; // selección de objeto en el tablero: códigos (dueño, copia, cardId)
            }
            if (_cardDecision.playerOptions != null)
            {
                var pids = new int[_cardDecision.playerOptions.Count];
                for (int i = 0; i < pids.Length; i++) pids[i] = _cardDecision.playerOptions[i] != null ? _cardDecision.playerOptions[i].playerId : -1;
                return pids; // selección de jugador: ids de jugador, no de carta
            }
            if (_cardDecision.options == null) return Array.Empty<int>();
            int pre = (_cardDecision.kind == 14 || _cardDecision.kind == KindViewHand || _cardDecision.kind == KindDeadBirdHand || _cardDecision.kind == KindGoatHead) ? 1 : 0; // kind 14: cuántas cartas son del otro jugador; The World: índice del dueño de la mano
            var ids = new int[_cardDecision.options.Count + pre];
            if (pre == 1) ids[0] = _cardDecision.swapTheirCount;
            for (int i = 0; i < _cardDecision.options.Count; i++) ids[i + pre] = _cardDecision.options[i] != null ? _cardDecision.options[i].cardId : -1;
            return ids;
        }
    }

    /// <summary>
    /// Elegir la tirada en la vista de la cadena. 'extra' trae (valor, jugador) de cada tirada candidata, de la más reciente a la más
    /// antigua; se emparejan con las tiradas pendientes de la cadena de este proceso. Devuelve false si no se pudieron emparejar todas.
    /// </summary>
    private bool TryBeginRollPickInChain(int extra)
    {
        var vals = new List<int>();
        var owners = new List<string>();
        for (int i = 0; i < 5; i++)
        {
            int code = (extra >> (6 * i)) & 63;
            int val = code & 7;
            if (val == 0) break;
            var who = GetPlayer(code >> 3);
            vals.Add(val);
            owners.Add(who != null ? who.playerName : null);
        }
        if (vals.Count < 2) return false;
        return ChainUI.Instance.BeginRollPick(vals.ToArray(), owners.ToArray(), idx => RequestAnswerCardPick(idx), () => RequestAnswerCardPick(-1),
            "Haz clic en la tirada a la que afecta el efecto");
    }

    private void ShowCardDecisionLocal(PlayerData player, CardData card, int kind, List<CardData> options = null, List<PlayerData> playerOptions = null, List<KeyValuePair<PlayerData, CardData>> itemOptions = null, int[] rawIds = null)
    {
        var ui = CardDecisionPromptUI.Instance;
        if (ui == null) return;
        if (IsGameOver) return; // la partida ya terminó: no se abren elecciones (Brimstone al matar a Mom's Heart)
        if (IsLocalPlayer(player))
        {
            if (kind == KindPlaceboAbility && card != null)
            {
                // Placebo / ? Card: la carta copiada, con una zona sobre cada habilidad ↷ (como The Bible)
                var pidx = PlaceboAbilityIndices(card);
                if (rawIds != null && rawIds.Length >= 1 && rawIds[0] != 0) pidx = pidx.FindAll(i => i < 30 && (rawIds[0] & (1 << i)) != 0); // solo las que se pueden usar
                // Sin lista de habilidades (objeto de un solo efecto): la preview muestra "Usar"
                // Se abre la preview de esa carta (p.ej. The Bible) como si se usara, y se elige ahí mismo
                if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.BeginCopyAbilityPick(card, pidx, RequestAnswerCardPick)) return;
                if (pidx.Count > 0) ui.ShowAbilityPick(card, $"{card.cardName}\n<size=60%>Elige qué habilidad copiar</size>", pidx, RequestAnswerCardPick);
                else ui.Show(card, $"{card.cardName}\n<size=60%>Copiar su habilidad</size>", "Usar", null, _ => RequestAnswerCardPick(0));
                return;
            }
            if (kind == 4 && rawIds != null && rawIds.Length >= 2)
            {
                BuildChoiceSet(rawIds[0], rawIds[1], out var ctitle, out var clabels, out var cenabled, out _);
                Sprite[] cicons = null;
                if (rawIds[0] == ChoiceSetNumber || rawIds[0] == ChoiceSetCrystalBall || rawIds[0] == ChoiceSetRedCandleNumber) // elegir el valor de un dado: caras de dado en vez de números
                {
                    cicons = new Sprite[clabels.Length];
                    for (int ci = 0; ci < cicons.Length; ci++) cicons[ci] = DiceFaceSprite(ci + 1);
                }
                else if (rawIds[0] == ChoiceSetGodhead || rawIds[0] == ChoiceSetSacredHeart) cicons = new[] { DiceFaceSprite(1), DiceFaceSprite(6) };
                else if (rawIds[0] == ChoiceSetClassicRoller) // las caras de los 2 dados
                {
                    cicons = new Sprite[2];
                    for (int ci = 0; ci < 2; ci++) cicons[ci] = DiceFaceSprite(Mathf.Clamp((rawIds[1] >> (5 * ci)) & 31, 1, 6));
                }
                else if (rawIds[0] == ChoiceSetMutantSpider) // las caras de los 4 dados
                {
                    cicons = new Sprite[4];
                    for (int ci = 0; ci < 4; ci++) cicons[ci] = DiceFaceSprite(Mathf.Clamp((rawIds[1] >> (5 * ci)) & 31, 1, 6));
                }
                else if (rawIds[0] == ChoiceSetRollPick) // cara del dado de cada tirada (el nombre de quien tiró va en el texto)
                {
                    cicons = new Sprite[clabels.Length];
                    for (int ci = 0; ci < cicons.Length; ci++) cicons[ci] = DiceFaceSprite(Mathf.Clamp((rawIds[1] >> (6 * ci)) & 7, 1, 6));
                }
                if (rawIds[0] == ChoiceSetRollPick && ChainUI.Instance != null && TryBeginRollPickInChain(rawIds[1]))
                {
                    // Varias tiradas en la cadena: se elige directamente en la cadena (como Butter Bean)
                }
                else if (rawIds[0] == ChoiceSetDiscard)
                {
                    // Elegir un descarte: directamente en el tablero, solo los que tienen carta
                    if (!DiscardPileBoardPicker.Begin(cenabled, "The Curse: elige un descarte", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
                }
                else if (rawIds[0] == ChoiceSetDeck)
                {
                    // Elegir un mazo: directamente en el tablero (como Sleight of Hand)
                    string dprompt = rawIds[1] == 1 ? "Elige un mazo para mirar su cima" : rawIds[1] == 2 ? "Cheese Grater: elige un mazo para revelar su cima"
                        : rawIds[1] == 3 ? "Sack Head: elige un mazo para mirar su cima" : rawIds[1] == 4 ? "Smart Fly: elige un mazo para mirar su cima"
                        : rawIds[1] == 5 ? "Holy Bony: elige un mazo para mirar y ordenar sus 3 cartas de la cima (clic derecho: no mirar)" : "The Curse: elige un mazo";
                    if (!DeckBoardPicker.Begin(dprompt, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
                }
                else if (rawIds[0] == ChoiceSetHangedDeck)
                {
                    // The Hanged Man: se elige en el tablero; solo resaltan los mazos que aún no se miraron
                    if (!DeckBoardPicker.Begin("The Hanged Man: elige qué mazo mirar (clic derecho: terminar)", RequestAnswerCardPick, cenabled)) RequestAnswerCardPick(-1);
                }
                else if (rawIds[0] == ChoiceSetEyeShadow)
                {
                    // Mom's Eye Shadow: un monstruo o el mazo de monstruos, directamente en el tablero (clic derecho: no cambiar)
                    if (!MonsterOrDeckBoardPicker.Begin("Mom's Eye Shadow: elige qué monstruo atacará (o el mazo de monstruos). Clic derecho: no cambiar", RequestAnswerCardPick, cenabled)) RequestAnswerCardPick(-1);
                }
                else if (rawIds[0] == ChoiceSetMonsterOrPlayer || rawIds[0] == ChoiceSetDaddyLongLegs || rawIds[0] == ChoiceSetRubberCement || rawIds[0] == ChoiceSetRedCandleHit || rawIds[0] == ChoiceSetWiz || rawIds[0] == ChoiceSetVirtues)
                {
                    // Bomb Bum / Daddy Long Legs: monstruo o jugador directamente en el tablero (borde verde pulsante en los elegibles)
                    string src = rawIds[0] == ChoiceSetDaddyLongLegs ? "Daddy Long Legs" : rawIds[0] == ChoiceSetRubberCement ? "Rubber Cement" : rawIds[0] == ChoiceSetRedCandleHit ? "Red Candle" : rawIds[0] == ChoiceSetWiz ? "The Wiz" : rawIds[0] == ChoiceSetVirtues ? "Book of Virtues" : "Bomb Bum";
                    if (!MonsterOrPlayerBoardPicker.Begin($"{src}: elige un monstruo o jugador: recibe 1 de daño", RequestAnswerCardPick, cenabled)) RequestAnswerCardPick(-1);
                }
                else if (rawIds[0] == ChoiceSetHemoMulti)
                {
                    // Hemoptysis: hasta 2 objetivos a la vez en el tablero (se marcan y se confirma con Terminar; con 2 se confirma solo)
                    if (!MultiMonsterOrPlayerPicker.Begin("Hemoptysis: elige hasta 2 monstruos o jugadores (1 de daño a cada uno)", 2, cenabled, list => RequestAnswerCardPickList(list.ToArray())))
                        RequestAnswerCardPickList(new int[0]);
                }
                else if (rawIds[0] == ChoiceSetMonster || rawIds[0] == ChoiceSetMonsterKill || rawIds[0] == ChoiceSetMonsterManual || rawIds[0] == ChoiceSetSpiderMod || rawIds[0] == ChoiceSetD10 || rawIds[0] == ChoiceSetPeep || rawIds[0] == ChoiceSetVoidMonster || rawIds[0] == ChoiceSetBossRush || rawIds[0] == ChoiceSetSumptorium || rawIds[0] == ChoiceSetHemoAttack || rawIds[0] == ChoiceSetGello)
                {
                    // Bob's Brain / Chaos Card / Monster Manual: elegir el monstruo directamente en el tablero (solo resaltan los elegibles)
                    string mp = rawIds[0] == ChoiceSetMonsterKill ? "Elige un monstruo para matarlo"
                        : rawIds[0] == ChoiceSetMonsterManual ? "Monster Manual: elige el monstruo que el jugador activo debe atacar"
                        : rawIds[0] == ChoiceSetSpiderMod ? "Spider Mod: elige un monstruo para descartarlo y reemplazarlo (clic derecho: no)"
                        : rawIds[0] == ChoiceSetD10 ? "Elige un espacio de monstruos para la carta" /* The D10, Dad's Key, Ouija Board */
                        : rawIds[0] == ChoiceSetPeep ? "Peep: elige el espacio de monstruo donde va The Bloat"
                        : rawIds[0] == ChoiceSetBossRush ? "Boss Rush!: elige el espacio de monstruos donde va el jefe"
                        : rawIds[0] == ChoiceSetVoidMonster ? "Void: elige un monstruo que no esté siendo atacado para ponerlo en el descarte"
                        : rawIds[0] == ChoiceSetSumptorium ? "Sumptorium: elige un monstruo (gana -1 al dado hasta el final del turno)"
                        : rawIds[0] == ChoiceSetHemoAttack ? "Hemoptysis: elige un monstruo (su ataque se vuelve 1)"
                        : rawIds[0] == ChoiceSetGello ? $"Gello: elige otro monstruo (recibe {(rawIds[1] >> 20) & 63} de daño)" : "Elige un monstruo: recibe 1 de daño";
                    if (!MonsterBoardPicker.Begin(mp, RequestAnswerCardPick, cenabled)) RequestAnswerCardPick(-1);
                }
                else
                {
                    Color[] ccolors = rawIds[0] == ChoiceSetFlush ? new[] { new Color(0.75f, 0.18f, 0.18f, 1f), new Color(0.85f, 0.65f, 0.1f, 1f) } // Flush!: monstruos rojo, tienda amarillo
                        : rawIds[0] == ChoiceSetGimpy ? new[] { new Color(0.85f, 0.65f, 0.1f, 1f), new Color(0.2f, 0.45f, 0.85f, 1f), new Color(0.75f, 0.18f, 0.18f, 1f) } // Gimpy: monedas amarillo, lootear azul, daño rojo
                        : null;
                    ui.ShowChoice(ctitle, clabels, cenabled, RequestAnswerCardPick, cicons, rawIds[0] == ChoiceSetChaosCard ? 2 : 0, ccolors); // Chaos Card: 2 x 2
                }
            }
            else if (kind == 14 && options != null && rawIds != null && rawIds.Length >= 1)
            {
                int tc = Mathf.Clamp(rawIds[0], 0, options.Count);
                var theirs = options.GetRange(0, tc);
                var mine = options.GetRange(tc, options.Count - tc);
                ui.ShowSwapPicker(theirs, mine, "Incubus\n<size=60%>Elige una carta de cada mano</size>", "Mano del otro jugador", (ti, mi) => RequestAnswerCardPick(ti < 0 || mi < 0 ? -1 : ti * 100 + mi));
            }
            else if (kind == 13 && options != null)
            {
                ui.ShowEdenReveal(options, RequestAnswerCardPick);
            }
            else if (kind == KindViewHand && options != null)
            {
                int rawOwner = rawIds != null && rawIds.Length >= 1 ? rawIds[0] : -1; // +100: Mom's Eye
                var owner = rawOwner >= 0 ? GetPlayer(rawOwner % 100) : null;
                string oname = owner != null ? owner.playerName : "un jugador";
                string src = rawOwner >= 100 ? "Mom's Eye" : "The World";
                ui.ShowCardViewer(options, $"{src}\n<size=60%>Mano de {oname} (clic en una carta para verla)</size>", "Ok", () => RequestAnswerCardPick(0));
            }
            else if ((kind == KindPickSoul || kind == KindDevilShop) && options != null)
            {
                string t2 = kind == KindPickSoul ? "Destruir un alma\n<size=60%>Elige un alma que controles para destruirla</size>"
                    : "The Devil\n<size=60%>Elige el objeto de la tienda que robas</size>";
                ui.ShowPicker(options, t2, null, RequestAnswerCardPick);
            }
            else if ((kind == KindContractDestroy || kind == KindContractSteal || kind == KindChaosDestroyItem) && itemOptions != null)
            {
                string ip2 = kind == KindContractDestroy ? "Contract from Below: elige un objeto tuyo para destruirlo"
                    : kind == KindContractSteal ? "Contract from Below: elige el objeto que robas"
                    : "Chaos Card: elige un objeto para destruirlo (clic derecho: cancelar)";
                if (!ItemBoardPicker.Begin(itemOptions, ip2, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindConjoinedKill && playerOptions != null)
            {
                if (!PlayerBoardPicker.Begin(playerOptions, "Conjoined Twin: elige otro jugador para matarlo", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindShadowOfWar && itemOptions != null)
            {
                if (!ItemBoardPicker.Begin(itemOptions, "Shadow of War: elige un objeto tuyo (no eterno) para destruirlo (obligatorio)", RequestAnswerCardPick, null, canCancel: false)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindHeavyHead && itemOptions != null)
            {
                if (!ItemBoardPicker.Begin(itemOptions, "Heavy Is the Head: elige el único objeto que recargas", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindEdensBlessing && itemOptions != null)
            {
                if (!ItemBoardPicker.Begin(itemOptions, "Eden's Blessing: elige un objeto tuyo para re-rolearlo (clic derecho: no)", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindChaosKillPlayer && playerOptions != null)
            {
                if (!PlayerBoardPicker.Begin(playerOptions, "Chaos Card: elige un jugador para matarlo", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindBlackCandleCurse && options != null)
            {
                ui.ShowPicker(options, "Black Candle\n<size=60%>Elige una maldición para darla a un jugador</size>", null, RequestAnswerCardPick);
            }
            else if (kind == KindForgetSoul && options != null)
            {
                ui.ShowPicker(options, "Forget Me Now\n<size=60%>Elige una de tus almas para destruirla</size>", null, RequestAnswerCardPick);
            }
            else if (kind == KindChaosSoul && options != null)
            {
                ui.ShowPicker(options, "Chaos Card\n<size=60%>Elige un alma para destruirla</size>", "Cancelar", RequestAnswerCardPick);
            }
            else if (kind == KindDeadBirdHand && options != null)
            {
                var victim = rawIds != null && rawIds.Length >= 1 ? GetPlayer(rawIds[0] % HandStealJoker) : null;
                string vname = victim != null ? victim.playerName : "un jugador";
                string src = rawIds != null && rawIds.Length >= 1 && rawIds[0] >= HandStealJoker ? "Joker" : "Dead Bird";
                ui.ShowPicker(options, $"{src}\n<size=60%>Mano de {vname}: elige una carta de Loot para robarla</size>", "No robar", RequestAnswerCardPick);
            }
            else if ((kind == KindDecoySwap || kind == KindDiplopiaPick) && itemOptions != null)
            {
                string ip3 = kind == KindDecoySwap ? "Decoy: elige el objeto de otro jugador por el que lo intercambias (clic derecho: cancelar)"
                    : "Diplopia: elige un objeto pasivo para copiarlo hasta el final del turno (clic derecho: cancelar)";
                var shop3 = kind == KindDiplopiaPick ? DecodeShopOptions(rawIds) : null; // Diplopia: también la tienda
                if (!ItemBoardPicker.Begin(itemOptions, ip3, RequestAnswerCardPick, shop3)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindGoatHead && options != null)
            {
                int done = rawIds != null && rawIds.Length >= 1 ? rawIds[0] : 0;
                ui.ShowPicker(options, $"Goat Head\n<size=60%>Elige una carta para descartarla (llevas {done}); al terminar looteas esa cantidad</size>", "Terminar", RequestAnswerCardPick);
            }
            else if ((kind == KindGlassCannon || kind == KindFingerMine || kind == KindFingerTheirs) && itemOptions != null)
            {
                string ip4 = kind == KindGlassCannon ? "Glass Cannon: elige otro objeto para destruirlo (obligatorio)"
                    : kind == KindFingerMine ? "Finger!: elige el objeto tuyo que das (clic derecho: no intercambiar)"
                    : "Finger!: elige el objeto que recibes a cambio (clic derecho: cancelar)";
                if (!ItemBoardPicker.Begin(itemOptions, ip4, RequestAnswerCardPick, null, canCancel: kind != KindGlassCannon)) RequestAnswerCardPick(-1);
            }
            else if ((kind == KindMonstrosTooth || kind == KindModelingClay) && itemOptions != null)
            {
                string ip5 = kind == KindMonstrosTooth ? "Monstro's Tooth: elige un objeto tuyo para destruirlo (obligatorio)"
                    : "Modeling Clay: elige un objeto para copiarlo (clic derecho: cancelar)";
                var shop5 = kind == KindModelingClay ? DecodeShopOptions(rawIds) : null; // Modeling Clay: también la tienda
                if (!ItemBoardPicker.Begin(itemOptions, ip5, RequestAnswerCardPick, shop5, canCancel: kind != KindMonstrosTooth)) RequestAnswerCardPick(-1);
            }
            else if ((kind == KindVoidShop || kind == KindCapriciousShop || kind == KindGlitchShop || kind == KindSpindownShop) && itemOptions != null)
            {
                string sp = kind == KindCapriciousShop ? "The Capricious: elige un objeto de la tienda para ponerlo en el descarte"
                    : kind == KindGlitchShop ? "Glitch: elige un objeto de la tienda (ganas sus habilidades)"
                    : kind == KindSpindownShop ? "Spindown Dice: puedes ganar un objeto de la tienda (clic derecho: no)"
                    : "Void: elige un objeto de la tienda para ponerlo en el descarte";
                if (!ItemBoardPicker.Begin(itemOptions, sp, RequestAnswerCardPick, DecodeShopOptions(rawIds), canCancel: kind == KindSpindownShop)) RequestAnswerCardPick(-1);
            }
            else if ((kind == KindDeadWeight || kind == KindAbyss) && itemOptions != null)
            {
                // Dead Weight: objetos no eternos o monstruos (códigos de "tienda" >= 1000 = espacio de monstruo); Abyss: tus objetos
                var raw = DecodeShopOptions(rawIds);
                var mons = new List<int>();
                foreach (var v in raw) if (v >= ShopCodeMonsterBase) mons.Add(v - ShopCodeMonsterBase);
                string dp = kind == KindDeadWeight ? "Dead Weight: elige un monstruo o un objeto no eterno para silenciarlo"
                    : "Abyss: elige un objeto tuyo para destruirlo (clic derecho: cancelar)";
                if (!ItemBoardPicker.Begin(itemOptions, dp, RequestAnswerCardPick, null, canCancel: kind == KindAbyss, monsterSlots: mons)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindSpindownItem && itemOptions != null)
            {
                if (!ItemBoardPicker.Begin(itemOptions, "Spindown Dice: elige un objeto no eterno para destruirlo (de un jugador o de la tienda)", RequestAnswerCardPick, DecodeShopOptions(rawIds), canCancel: false)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindRestock)
            {
                if (!ShopMultiPicker.Begin(DecodeShopOptions(rawIds), "Restock: marca los objetos de la tienda que quieres descartar y pulsa Terminar", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindGuppyPick && options != null)
            {
                ui.ShowPicker(options, "Objeto de Guppy\n<size=60%>Elige el objeto de Guppy del mazo de Tesoros que ganas</size>", null, RequestAnswerCardPick);
            }
            else if (kind == KindDeeperMonster && options != null)
            {
                ui.ShowMultiOrderPicker(options, "We Need To Go Deeper!\n<size=60%>Elige los monstruos que vuelven a la cima del mazo, en orden (1 = la cima). Puedes no elegir ninguno</size>", "Confirmar", list => RequestAnswerCardPickList(list.ToArray()));
            }
            else if (kind == KindLambSoul && options != null)
            {
                ui.ShowPicker(options, $"The Lamb\n<size=60%>Elige el alma que le das a {LambReceiverName}</size>", null, RequestAnswerCardPick);
            }
            else if (kind == KindShovelMonster && options != null)
            {
                ui.ShowPicker(options, "The Shovel\n<size=60%>Elige el monstruo del descarte que vuelve a la cima del mazo</size>", null, RequestAnswerCardPick);
            }
            else if ((kind == KindDeathKill || kind == KindDankGlobin || kind == KindGreedling || kind == KindGreedRichest || kind == KindMulliboom || kind == KindMomsEye || kind == KindRingOfFlies || kind == KindWizoob || kind == KindLambPlayer) && playerOptions != null)
            {
                string pp = kind == KindDeathKill ? "Elige un jugador vivo: ese jugador muere"
                    : kind == KindWizoob ? "Wizoob: elige un jugador: destruye un alma que controle"
                    : kind == KindLambPlayer ? "The Lamb: puedes elegir a otro jugador: te da un alma que controle (clic derecho: no elegir)"
                    : kind == KindMulliboom ? "Mulliboom: elige un jugador: recibe 3 de daño"
                    : kind == KindRingOfFlies ? "Ring of Flies: elige un jugador: le robas una carta de Loot al azar"
                    : kind == KindMomsEye ? "Mom's Eye: elige un jugador para mirar su mano"
                    : kind == KindDankGlobin ? "Elige un jugador: descarta 2 cartas de Loot"
                    : kind == KindGreedling ? "Greedling: elige un jugador: pierde 7¢"
                    : "Greed!: elige al jugador con más ¢: pierde todo su ¢";
                if (!PlayerBoardPicker.Begin(playerOptions, pp, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindTwoOfClubs && playerOptions != null)
            {
                if (!PlayerBoardPicker.Begin(playerOptions, "Two of Clubs: elige un jugador: lootea el doble hasta el final del turno", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindD20Item && itemOptions != null)
            {
                var d20Shop = DecodeShopOptions(rawIds);
                if (!ItemBoardPicker.Begin(itemOptions, d20Shop != null && d20Shop.Count > 0 ? "Re-rolear: elige un objeto (de un jugador o de la tienda)" : "Re-rolear: elige uno de tus objetos", RequestAnswerCardPick, d20Shop, canCancel: false)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindD4Player && playerOptions != null)
            {
                if (!PlayerBoardPicker.Begin(playerOptions, "The D4: elige un jugador: re-rolea todos sus objetos", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindShadowItem && itemOptions != null)
            {
                if (!ItemBoardPicker.Begin(itemOptions, "Shadow: elige qué objeto destruye el jugador que murió", RequestAnswerCardPick, null, canCancel: false)) RequestAnswerCardPick(-1);
            }
            else if ((kind == KindDetonatorVote || kind == KindPayToPlay || kind == KindPlacebo || kind == KindDeadHandSteal) && itemOptions != null)
            {
                string ip6 = kind == KindDetonatorVote ? "Remote Detonator: vota por un objeto para destruirlo (clic derecho: no votar)"
                    : kind == KindDeadHandSteal ? "Mom's Dead Hand: elige el objeto que robas (clic derecho: no robar)"
                    : kind == KindPayToPlay ? "Pay To Play: elige el objeto que robas"
                    : "Elige un objeto para copiar su habilidad ↷ (clic derecho: cancelar)";
                var shop6 = kind == KindPlacebo ? DecodeShopOptions(rawIds) : null;
                if (!ItemBoardPicker.Begin(itemOptions, ip6, RequestAnswerCardPick, shop6)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindRazorBlade && playerOptions != null)
            {
                if (!PlayerBoardPicker.Begin(playerOptions, "Razor Blade: elige un jugador: recibe 1 de daño", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindShovelPlayer && playerOptions != null)
            {
                if (!PlayerBoardPicker.Begin(playerOptions, "Mom's Shovel: elige a quién robarle un alma", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindShovelSoul && options != null)
            {
                ui.ShowPicker(options, "Mom's Shovel\n<size=60%>Elige el alma que robas</size>", null, RequestAnswerCardPick);
            }
            else if (kind == KindMomsRazor) ui.Show(card, "Mom's Razor\n<size=60%>Alguien tiró un 6: ¿causarle 1 de daño?</size>", "Dañar", "No", RequestAnswerCardDecision);
            else if (kind == KindSmartFly) ui.Show(card, "Smart Fly\n<size=60%>¿Poner esta carta en el descarte o dejarla en la cima?</size>", "Al descarte", "Dejarla en la cima", RequestAnswerCardDecision);
            else if (kind == KindTelepathy) ui.Show(card, $"Telepathy for Dummies\n<size=60%>¿Cambiar el resultado de tu tirada a {Mathf.Max(1, player.telepathyNumber)}?</size>", "Cambiar", "No cambiar", RequestAnswerCardDecision);
            else if (kind == KindAngelicCancel) ui.Show(card, "Angelic Intervention\n<size=60%>¿Cancelar el ataque a este monstruo? (el ataque se gasta)</size>", "Cancelar ataque", "Atacar", RequestAnswerCardDecision);
            else if (kind == KindMomsBox) ui.Show(card, "Mom's Box\n<size=60%>Alguien tiró un 4: ¿lootear 1 y luego descartar una carta de Loot?</size>", "Lootear", "No", RequestAnswerCardDecision);
            else if (kind == KindIsaacsBlessing) ui.Show(card, "Isaac's Blessing\n<size=60%>Sacaste un 1 o un 6: ¿volver a tirarlo?</size>", "Re-tirar", "Dejarlo", RequestAnswerCardDecision);
            else if (kind == KindMirror) ui.Show(card, "The Mirror\n<size=60%>¿Pagar vida hasta quedar en 1? Si lo haces, ganas +1 tesoro por cada monstruo que muera este turno</size>", "Pagar", "No", RequestAnswerCardDecision);
            else if (kind == KindPlanetarium) ui.Show(card, "Planetarium\n<size=60%>¿Ganar +1 tesoro?</size>", "Ganar tesoro", "No", RequestAnswerCardDecision);
            else if (kind == KindKeepersBargain) ui.Show(card, "Keeper's Bargain\n<size=60%>¿Ganar 1¢? (quien lo activó gana 1¢ más por cada jugador que acepte)</size>", "Ganar 1¢", "No", RequestAnswerCardDecision);
            else if (kind == KindDadsLostCoin) ui.Show(card, $"{(card != null ? card.cardName : "Dad's Lost Coin")}\n<size=60%>Se tiró un {LostCoinValue(card)}: ¿forzar a volver a tirarlo?</size>", "Re-tirar", "No", RequestAnswerCardDecision);
            else if (kind == KindCheeseGrater) ui.Show(card, "Cheese Grater\n<size=60%>¿Poner esta carta en el descarte?</size>", "Al descarte", "Dejarla en la cima", RequestAnswerCardDecision);
            else if (kind == KindJudgementPlayer && playerOptions != null)
            {
                if (!PlayerBoardPicker.Begin(playerOptions, "Judgement: elige al jugador con más almas (destruye una)", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindLemegetonDestroy && itemOptions != null)
            {
                if (!ItemBoardPicker.Begin(itemOptions, "Lemegeton: elige un objeto no eterno tuyo para destruirlo (obligatorio)", RequestAnswerCardPick, null, canCancel: false)) RequestAnswerCardPick(-1);
            }
            else if ((kind == KindDevilDestroy || kind == KindDevilSteal) && itemOptions != null)
            {
                string ip = kind == KindDevilDestroy ? "The Devil: elige un objeto tuyo para destruirlo (clic derecho: cancelar)" : "The Devil: elige el objeto que robas (de un jugador o de la tienda, obligatorio)";
                var shop = kind == KindDevilSteal ? DecodeShopOptions(rawIds) : null;
                if (!ItemBoardPicker.Begin(itemOptions, ip, RequestAnswerCardPick, shop, canCancel: kind == KindDevilDestroy)) RequestAnswerCardPick(-1);
            }
            else if ((kind == 8 || kind == 9 || kind == 10 || kind == 11 || kind == 17) && options != null)
            {
                string t = kind == 17 ? "Guppy's Head\n<size=60%>Elige la carta de Loot de tu mano que das</size>"
                    : kind == 8 ? "Incubus\n<size=60%>Mano del jugador: elige la carta que quieres a cambio (cancela para no intercambiar)</size>"
                    : kind == 9 ? "Incubus\n<size=60%>Elige la carta de tu mano que das a cambio</size>"
                    : kind == 10 ? "Incubus\n<size=60%>Elige la carta de tu mano que va sobre la cima del mazo de Loot</size>"
                    : "Forever Alone\n<size=60%>Elige la carta de Loot que descartas</size>";
                ui.ShowPicker(options, t, kind == 8 ? "No intercambiar" : null, RequestAnswerCardPick);
            }
            else if ((kind == 3 || kind == 5 || kind == 6 || kind == 7 || kind == 15 || kind == 18 || kind == KindDivorcePlayer || kind == KindAthamePlayer || kind == KindAdmirationPlayer
                || kind == KindSoulbondPlayer || kind == KindSiblingPlayer || kind == KindClassicPlayer || kind == KindVirtuesPlayer || kind == KindBonusSoulPlayer) && playerOptions != null)
            {
                string pprompt = kind == KindBonusSoulPlayer ? $"{BonusSoulPickName}: elige qué jugador gana esta alma (empatados con menos)"
                    : kind == KindSoulbondPlayer ? "Soulbond: elige a otro jugador (ese jugador muere)"
                    : kind == KindSiblingPlayer ? "Sibling Rivalry: elige a un jugador no activo (se une al próximo ataque del jugador activo). Clic derecho: cancelar"
                    : kind == KindClassicPlayer ? "Classic Roller: elige a otro jugador (elegirá cuál de los 2 dados queda)"
                    : kind == KindVirtuesPlayer ? "Book of Virtues: elige a otro jugador (los dos lootean 1)"
                    : kind == KindAdmirationPlayer ? "Distant Admiration: elige a otro jugador (te da una carta de Loot que juegas al instante)"
                    : kind == KindDivorcePlayer ? "Divorce Papers: elige a otro jugador (te da la mitad de sus ¢ y cartas de Loot, y un objeto)"
                    : kind == KindAthamePlayer ? "Athame: elige un jugador (descarta 2 cartas de Loot)"
                    : kind == 5 ? "Dagaz: elige un jugador (se previene el próximo daño que reciba este turno)"
                    : kind == 6 ? "Incubus: elige un jugador para mirar su mano"
                    : kind == 7 ? "Elige a otro jugador para robarle monedas"
                    : kind == 15 ? "Maldición: elige a qué jugador se la das"
                    : kind == 18 ? "Guppy's Head: elige a un jugador (te da una carta de Loot)"
                    : "Brimstone: elige a otro jugador (recibe 1 de daño)";
                if (!PlayerBoardPicker.Begin(playerOptions, pprompt, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == 16 && itemOptions != null)
            {
                // Las maldiciones no tienen carta en el tablero: se elige entre sus cartas en un panel
                var curseCards = new List<CardData>();
                var curseIdx = new List<int>(); // índice real de cada carta mostrada (las que este cliente no encuentra no se muestran)
                for (int ci = 0; ci < itemOptions.Count; ci++) if (itemOptions[ci].Value != null) { curseCards.Add(itemOptions[ci].Value); curseIdx.Add(ci); }
                ui.ShowPicker(curseCards, "Dagaz\n<size=60%>Elige una maldición para destruirla</size>", "Cancelar", pi => RequestAnswerCardPick(pi >= 0 && pi < curseIdx.Count ? curseIdx[pi] : -1));
            }
            else if ((kind == KindGameBreakingBug || kind == KindHourglass) && itemOptions != null)
            {
                string prompt = kind == KindGameBreakingBug ? "Game Breaking Bug!: elige un objeto para re-rolearlo (clic derecho: ninguno)"
                                                            : "Hourglass: elige un objeto para desactivarlo (clic derecho: ninguno)";
                if (!ItemBoardPicker.Begin(itemOptions, prompt, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == KindDivorceItem && itemOptions != null)
            {
                if (!ItemBoardPicker.Begin(itemOptions, "Divorce Papers: elige el objeto que das", RequestAnswerCardPick, null, canCancel: false)) RequestAnswerCardPick(-1);
            }
            else if ((kind == 1 || kind == 2) && itemOptions != null)
            {
                string prompt = kind == 16 ? "Dagaz: elige una maldición para destruirla (clic derecho: cancelar)" : kind == 1 ? "Elige un objeto para recargar (clic derecho: ninguno)" : "Elige el objeto que vas a dar (clic derecho: cancelar)";
                if (!ItemBoardPicker.Begin(itemOptions, prompt, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == 12) ui.Show(card, "Cima del mazo\n<size=60%>Esta es la carta de la cima</size>", "Ok", null, RequestAnswerCardDecision);
            else ui.Show(card, "Cima del mazo\n<size=60%>¿Poner esta carta en el fondo del mazo?</size>", "Al fondo", "Dejarla", RequestAnswerCardDecision);
        }
        else
        {
            string who = player.playerName;
            if (kind == KindCheeseGrater && card != null) { ui.ShowReveal(card, $"Cheese Grater: {who} reveló esta carta\n<size=60%>Está decidiendo si va al descarte o se queda en la cima</size>"); return; }
            if (kind == 4 && rawIds != null && rawIds.Length >= 2) { BuildChoiceSet(rawIds[0], rawIds[1], out _, out _, out _, out var wt); ui.ShowWaiting($"{who} {wt}"); return; }
            ui.ShowWaiting(kind == 1 ? $"{who} está eligiendo qué objeto recargar..."
                : kind == 2 ? $"{who} está eligiendo qué objeto donar..."
                : kind == 3 ? $"{who} está eligiendo a quién hacer daño..."
                : kind == 5 ? $"{who} está eligiendo a quién proteger..."
                : kind == 6 ? $"{who} está eligiendo la mano de quién mirar..."
                : kind == 7 ? $"{who} está eligiendo a quién robarle monedas..."
                : kind == 15 ? $"{who} está eligiendo a quién dar la maldición..."
                : kind == 18 ? $"{who} está eligiendo quién le da una carta de Loot..."
                : kind == 16 ? $"{who} está eligiendo qué maldición destruir..."
                : (kind == 8 || kind == 9 || kind == 14) ? $"{who} está intercambiando cartas de la mano (Incubus)..."
                : kind == 10 ? $"{who} está eligiendo una carta para poner sobre el mazo de Loot..."
                : kind == 11 ? $"{who} está eligiendo una carta de Loot para descartar..."
                : kind == 17 ? $"{who} está eligiendo qué carta de Loot dar (Guppy's Head)..."
                : kind == 13 ? $"{who} está eligiendo su objeto inicial (Eden)..."
                : kind == KindViewHand ? $"{who} está mirando las manos de los jugadores (The World)..."
                : kind == KindJudgementPlayer ? $"{who} está eligiendo quién pierde un alma (Judgement)..."
                : kind == KindPickSoul ? $"{who} está eligiendo qué alma destruir..."
                : kind == KindDevilDestroy ? $"{who} está eligiendo qué objeto destruir (The Devil)..."
                : kind == KindContractDestroy ? $"{who} está eligiendo qué objeto destruir (Contract from Below)..."
                : kind == KindContractSteal ? $"{who} está eligiendo qué objeto robar (Contract from Below)..."
                : kind == KindChaosDestroyItem ? $"{who} está eligiendo qué objeto destruir (Chaos Card)..."
                : kind == KindConjoinedKill ? $"{who} está eligiendo a quién matar (Conjoined Twin)..."
                : kind == KindEdensBlessing ? $"{who} decide si re-rolea un objeto (Eden's Blessing)..."
                : kind == KindChaosKillPlayer ? $"{who} está eligiendo a quién matar (Chaos Card)..."
                : kind == KindChaosSoul ? $"{who} está eligiendo qué alma destruir (Chaos Card)..."
                : kind == KindCheeseGrater ? $"{who} reveló la cima de un mazo y decide si la descarta (Cheese Grater)..."
                : kind == KindDeadBirdHand ? $"{who} está mirando una mano para robar una carta..."
                : kind == KindDecoySwap ? $"{who} está eligiendo con qué objeto intercambiar el Decoy..."
                : kind == KindDiplopiaPick ? $"{who} está eligiendo qué objeto copiar (Diplopia)..."
                : kind == KindDadsLostCoin ? $"{who} decide si fuerza a re-tirar el {LostCoinValue(card)} ({(card != null ? card.cardName : "Dad's Lost Coin")})..."
                : kind == KindMirror ? $"{who} decide si paga vida (The Mirror)..."
                : kind == KindShadowOfWar ? $"{who} está eligiendo qué objeto destruye (Shadow of War)..."
                : kind == KindIsaacsBlessing ? $"{who} decide si vuelve a tirar (Isaac's Blessing)..."
                : kind == KindPlanetarium ? $"{who} decide si gana un tesoro (Planetarium)..."
                : kind == KindKeepersBargain ? $"{who} decide si gana 1¢ (Keeper's Bargain)..."
                : kind == KindLemegetonDestroy ? $"{who} está eligiendo qué objeto destruir (Lemegeton)..."
                : kind == KindHeavyHead ? $"{who} está eligiendo qué objeto recarga (Heavy Is the Head)..."
                : kind == KindGoatHead ? $"{who} está descartando cartas de Loot (Goat Head)..."
                : kind == KindGlassCannon ? $"{who} está eligiendo qué objeto destruir (Glass Cannon)..."
                : kind == KindMonstrosTooth ? $"{who} está eligiendo qué objeto destruir (Monstro's Tooth)..."
                : kind == KindDetonatorVote ? $"{who} está votando qué objeto destruir (Remote Detonator)..."
                : kind == KindShadowItem ? $"{who} está eligiendo qué objeto se destruye (Shadow)..."
                : kind == KindD20Item ? $"{who} está eligiendo qué objeto re-rolear..."
                : kind == KindForgetSoul ? $"{who} está eligiendo qué alma destruir (Forget Me Now)..."
                : kind == KindBlackCandleCurse ? $"{who} está eligiendo qué maldición dar (Black Candle)..."
                : kind == KindAdmirationPlayer ? $"{who} está eligiendo a quién aplicar Distant Admiration..."
                : kind == KindBonusSoulPlayer ? $"{who} está eligiendo quién gana {BonusSoulPickName}..."
                : kind == KindSoulbondPlayer ? $"{who} está eligiendo quién muere con él (Soulbond)..."
                : kind == KindSiblingPlayer ? $"{who} está eligiendo a quién unir al ataque (Sibling Rivalry)..."
                : kind == KindClassicPlayer ? $"{who} está eligiendo quién decide el resultado (Classic Roller)..."
                : kind == KindVirtuesPlayer ? $"{who} está eligiendo con quién lootear (Book of Virtues)..."
                : kind == KindDivorcePlayer ? $"{who} está eligiendo a quién aplicar Divorce Papers..."
                : kind == KindAthamePlayer ? $"{who} está eligiendo quién descarta 2 cartas de Loot (Athame)..."
                : kind == KindDivorceItem ? $"{who} está eligiendo qué objeto dar (Divorce Papers)..."
                : kind == KindGameBreakingBug ? $"{who} está eligiendo qué objeto re-rolear (Game Breaking Bug!)..."
                : kind == KindHourglass ? $"{who} está eligiendo qué objeto desactivar (Hourglass)..."
                : kind == KindPlaceboAbility ? $"{who} está eligiendo qué habilidad copiar{(card != null ? $" de {card.cardName}" : "")}..."
                : kind == KindShovelMonster ? $"{who} está eligiendo un monstruo del descarte (The Shovel)..."
                : kind == KindGuppyPick ? $"{who} está eligiendo un objeto de Guppy..."
                : kind == KindTwoOfClubs ? $"{who} está eligiendo quién lootea el doble (Two of Clubs)..."
                : kind == KindDeathKill ? $"{who} está eligiendo a quién matar..."
                : kind == KindWizoob ? $"{who} está eligiendo quién destruye un alma (Wizoob)..."
                : kind == KindLambPlayer ? $"{who} está eligiendo quién le da un alma (The Lamb)..."
                : kind == KindLambSoul ? $"{who} está eligiendo qué alma entregar (The Lamb)..."
                : kind == KindDeeperMonster ? $"{who} está eligiendo monstruos del descarte (We Need To Go Deeper!)..."
                : kind == KindMulliboom ? $"{who} está eligiendo quién recibe 3 de daño (Mulliboom)..."
                : kind == KindMomsEye ? $"{who} está eligiendo de quién mirar la mano (Mom's Eye)..."
                : kind == KindDeadHandSteal ? $"{who} está eligiendo qué objeto robar (Mom's Dead Hand)..."
                : kind == KindDankGlobin ? $"{who} está eligiendo quién descarta 2 cartas de Loot..."
                : kind == KindRingOfFlies ? $"{who} está eligiendo a quién robarle una carta de Loot (Ring of Flies)..."
                : kind == KindGreedling ? $"{who} está eligiendo quién pierde 7¢ (Greedling)..."
                : kind == KindGreedRichest ? $"{who} está eligiendo quién pierde todo su ¢ (Greed!)..."
                : kind == KindD4Player ? $"{who} está eligiendo quién re-rolea todos sus objetos (The D4)..."
                : kind == KindPayToPlay ? $"{who} está eligiendo qué objeto robar (Pay To Play)..."
                : kind == KindRestock ? $"{who} está descartando objetos de la tienda (Restock)..."
                : kind == KindVoidShop ? $"{who} está eligiendo qué objeto de la tienda poner en el descarte (Void)..."
                : kind == KindCapriciousShop ? $"{who} está eligiendo qué objeto de la tienda poner en el descarte (The Capricious)..."
                : kind == KindGlitchShop ? $"{who} está eligiendo un objeto de la tienda (Glitch)..."
                : kind == KindSpindownItem ? $"{who} está eligiendo qué objeto destruir (Spindown Dice)..."
                : kind == KindDeadWeight ? $"{who} está eligiendo qué silenciar (Dead Weight)..."
                : kind == KindAbyss ? $"{who} está eligiendo qué objeto destruir (Abyss)..."
                : kind == KindSpindownShop ? $"{who} está decidiendo si gana un objeto de la tienda (Spindown Dice)..."
                : kind == KindPlacebo ? $"{who} está eligiendo qué habilidad copiar (Placebo)..."
                : kind == KindRazorBlade ? $"{who} está eligiendo a quién dañar (Razor Blade)..."
                : kind == KindModelingClay ? $"{who} está eligiendo qué objeto copiar (Modeling Clay)..."
                : (kind == KindShovelPlayer || kind == KindShovelSoul) ? $"{who} está eligiendo qué alma robar (Mom's Shovel)..."
                : kind == KindMomsRazor ? $"{who} decide si causa 1 de daño (Mom's Razor)..."
                : kind == KindAngelicCancel ? $"{who} decide si cancela su ataque (Angelic Intervention)..."
                : kind == KindSmartFly ? $"{who} mira la cima de un mazo (Smart Fly)..."
                : kind == KindTelepathy ? $"{who} decide si cambia su tirada (Telepathy for Dummies)..."
                : kind == KindMomsBox ? $"{who} decide si lootea y descarta (Mom's Box)..."
                : (kind == KindFingerMine || kind == KindFingerTheirs) ? $"{who} está eligiendo objetos para intercambiar (Finger!)..."
                : (kind == KindDevilSteal || kind == KindDevilShop) ? $"{who} está eligiendo qué objeto robar (The Devil)..."
                : $"{who} está mirando la cima de un mazo...");
        }
    }

    /// <summary>Servidor/offline: respuesta del jugador.</summary>
    internal void AnswerCardDecision(PlayerData p, bool yes)
    {
        var d = _cardDecision;
        if (d == null || d.player != p || d.onPick != null) return;
        _cardDecision = null;
        ResumeTurnTimer();
        OnCardDecisionChanged?.Invoke(d.player, d.card, false);
        CardDecisionPromptUI.Instance?.Hide();
        CardPreviewUI.CancelCopyPickIfActive();
        try { d.onAnswer?.Invoke(yes); }
        catch (Exception ex) { Debug.LogError($"[Trinket] Error al responder la consulta: {ex}"); }
    }

    /// <summary>Acción de la UI local.</summary>
    public void RequestAnswerCardDecision(bool yes)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.AnswerCardDecisionServerRpc(yes);
        else if (_cardDecision != null) AnswerCardDecision(_cardDecision.player, yes);
    }

    /// <summary>Clientes: refleja la consulta abierta/cerrada por el servidor.</summary>
    internal void Network_MirrorCardDecision(PlayerData player, CardData card, bool open, int kind = 0, List<CardData> options = null, List<PlayerData> playerOptions = null, List<KeyValuePair<PlayerData, CardData>> itemOptions = null, int[] rawIds = null)
    {
        var ui = CardDecisionPromptUI.Instance;
        if (ui == null) return;
        if (!open) { ui.Hide(); CardPreviewUI.CancelCopyPickIfActive(); ShopMultiPicker.CancelIfActive(); ItemBoardPicker.CancelIfActive(); PlayerBoardPicker.CancelIfActive(); DeckBoardPicker.CancelIfActive(); DiscardPileBoardPicker.CancelIfActive(); MonsterBoardPicker.CancelIfActive(); MonsterOrDeckBoardPicker.CancelIfActive(); MonsterOrPlayerBoardPicker.CancelIfActive(); ChainUI.CancelAmongSelectionIfActive(); return; }
        if (player == null || (card == null && kind != 3 && kind != 4 && kind < 5)) return;
        ShowCardDecisionLocal(player, card, kind, options, playerOptions, itemOptions, rawIds);
    }

    private void UpdateCardDecisionTimeout()
    {
        var d = _cardDecision;
        if (d == null || GameClock.Now <= d.deadline) return;
        if (d.onPick != null) AnswerCardPick(d.player, -1); else AnswerCardDecision(d.player, false);
    }

    /// <summary>Mueve la carta superior de un mazo al fondo (Golden Horseshoe). Solo servidor/offline; la copia de los clientes se corrige con el mirror de mazo.</summary>
    internal void MoveTopCardToBottom(DeckType deck)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        var list = GetDeck(deck);
        if (list == null || list.Count < 2) return;
        // Loot/Monstruo: la cima es el índice 0; Tesoro: el final (ver DrawCard)
        CardData moved;
        if (deck == DeckType.Treasure)
        {
            var top = list[list.Count - 1];
            list.RemoveAt(list.Count - 1);
            list.Insert(0, top);
            moved = top;
        }
        else
        {
            var top = list[0];
            list.RemoveAt(0);
            list.Add(top);
            moved = top;
        }
        OnDeckTopToBottom?.Invoke((int)deck);
        StartCoroutine(DeckTopToBottomFlightRoutine(deck));
    }

    /// <summary>Servidor: la carta de la cima de un mazo pasó al fondo (los clientes reproducen la animación).</summary>
    public event Action<int> OnDeckTopToBottom;

    internal void Network_MirrorDeckTopToBottom(int deck) => StartCoroutine(DeckTopToBottomFlightRoutine((DeckType)deck));

    /// <summary>Solo visual: una carta (dorso) sube desde el mazo y vuelve a bajar, metiéndose por debajo del mazo.</summary>
    private System.Collections.IEnumerator DeckTopToBottomFlightRoutine(DeckType deck)
    {
        AudioManager.Play(GameAudioHooks.SfxToDeck, 0.9f, 0.05f, 0.08f); // se mete por debajo del mazo
        RectTransform layer = animationLayer;
        if (layer == null && playerHandUI != null)
        {
            var canvas = playerHandUI.GetComponentInParent<Canvas>();
            if (canvas != null) layer = canvas.transform as RectTransform;
        }
        var pos = TryGetDeckScreenPosition(deck);
        Sprite sprite = DeckBackSprite(deck);
        if (layer == null || !pos.HasValue || sprite == null) yield break;
        var cv = layer.GetComponentInParent<Canvas>();
        Camera cam = cv != null && cv.renderMode != RenderMode.ScreenSpaceOverlay ? cv.worldCamera : null;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, pos.Value, cam, out var p0)) yield break;
        Vector2 size = animCardSize;
        var prefabRect = cardPrefab != null ? cardPrefab.GetComponent<RectTransform>() : null;
        if (usePrefabSizeForAnim && prefabRect != null && prefabRect.sizeDelta != Vector2.zero) size = prefabRect.sizeDelta * prefabSizeAnimScale;
        var temp = new GameObject("DeckToBottomAnim", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        var rt = temp.GetComponent<RectTransform>();
        rt.SetParent(layer, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = p0;
        var img = temp.GetComponent<Image>();
        img.sprite = sprite; img.raycastTarget = false; img.preserveAspect = true;
        var cg = temp.GetComponent<CanvasGroup>();
        float rise = size.y * 0.75f;
        // Sube por encima del mazo...
        yield return rt.DOAnchorPos(p0 + new Vector2(0f, rise), 0.3f).SetEase(Ease.OutQuad).SetLink(temp).WaitForCompletion();
        yield return new WaitForSeconds(0.12f);
        // ...y vuelve a bajar metiéndose POR DEBAJO: se achica un poco y se desvanece al llegar (queda tapada por el mazo)
        var seq = DOTween.Sequence().SetLink(temp);
        seq.Append(rt.DOAnchorPos(p0 + new Vector2(0f, -size.y * 0.08f), 0.35f).SetEase(Ease.InQuad));
        seq.Join(rt.DOScale(0.9f, 0.35f));
        seq.Insert(0.18f, cg.DOFade(0f, 0.17f));
        yield return seq.WaitForCompletion();
        Destroy(temp);
    }

    private Sprite DeckBackSprite(DeckType deck)
    {
        // Reverso propio de cada mazo (antes usaba el de Loot para todos: el backSprite de las cartas no siempre está asignado)
        string name = deck == DeckType.Treasure ? "Treasure_Back" : deck == DeckType.Monster ? "Monster_Back" : deck == DeckType.Room ? "Room_Back" : "Loot_Back";
        var sp = Resources.Load<Sprite>("Cards/Back/" + name);
        return sp != null ? sp : cardBackSprite;
    }

    /// <summary>La carta de la cima de un mazo (sin sacarla), o null.</summary>
    internal CardData PeekTopCard(DeckType deck)
    {
        var list = GetDeck(deck);
        if (list == null || list.Count == 0) return null;
        return deck == DeckType.Treasure ? list[list.Count - 1] : list[0];
    }
}
