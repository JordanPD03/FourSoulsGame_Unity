using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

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
        OnItemsChanged?.Invoke(player);
    }

    internal void Network_MirrorItemGained(PlayerData player, CardData card)
    {
        if (player == null || card == null) return;
        var list = card.isPassive ? player.passiveItems : player.activeItems;
        if (!list.Exists(c => c != null && c.cardId == card.cardId && ReferenceEquals(c, card))) list.Add(card);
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
                foreach (var trig in item.passiveTriggers)
                {
                    if (trig == null || trig.trigger != ev || trig.effects == null || trig.effects.Count == 0) continue;
                    if (trig.replacesGain != onlyReplacing) continue; // los reemplazos van por TryBeginCoinReplacement; los demás, por el camino normal
                    if (trig.onlyOnOwnTurn && subject != GetCurrentPlayer()) continue;
                    if (trig.oncePerTurn && item.triggerSpent) continue;
                    bool canTrigger = true;
                    foreach (var fx in trig.effects) if (fx != null && !fx.CanTrigger(this, subject)) { canTrigger = false; break; }
                    if (!canTrigger) continue; // nada sobre qué actuar (Brimstone sin otro jugador vivo): no entra en la cadena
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
                    PushChainLink(link);
                    any = true;
                }
            }
        }
        finally { EndChainBatch(); }
        return any;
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
    public bool AddAttackForCurrentRoll(int amount)
    {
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
            waited += Time.unscaledDeltaTime;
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
    }
    private CardDecision _cardDecision;
    private const float CardDecisionTimeoutSeconds = 30f;

    public bool IsCardDecisionOpen => _cardDecision != null;
    public PlayerData CardDecisionPlayer => _cardDecision != null ? _cardDecision.player : null;
    public CardData CardDecisionCard => _cardDecision != null ? _cardDecision.card : null;
    public int CardDecisionKind => _cardDecision != null ? _cardDecision.kind : 0;

    /// <summary>Servidor/offline: pregunta a 'player' (Sí/No) viendo 'card'. La cadena espera la respuesta.</summary>
    internal void BeginCardDecision(PlayerData player, CardData card, Action<bool> onAnswer, int kind = 0)
    {
        if (player == null || card == null) { onAnswer?.Invoke(false); return; }
        _cardDecision = new CardDecision { player = player, card = card, onAnswer = onAnswer, kind = kind, deadline = Time.unscaledTime + CardDecisionTimeoutSeconds };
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
        _cardDecision = new CardDecision { player = player, card = all[0], options = all, onPick = onPick, kind = 14, swapTheirCount = theirs.Count, deadline = Time.unscaledTime + CardDecisionTimeoutSeconds };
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

    private IEnumerator GiveChosenLootRoutine(PlayerData receiver, PlayerData giver)
    {
        CardData c = null;
        if (giver.hand.Count == 1) c = giver.hand[0];
        else yield return PickHandCardRoutine(giver, 3, x => c = x);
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
        _cardDecision = new CardDecision { player = player, card = options[0], options = options, onPick = onPick, kind = kind, deadline = Time.unscaledTime + CardDecisionTimeoutSeconds };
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
        _cardDecision = new CardDecision { player = chooser, card = options[0].Value, itemOptions = options, onPick = onPick, kind = kind, deadline = Time.unscaledTime + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(chooser, options[0].Value, true);
        ShowCardDecisionLocal(chooser, options[0].Value, kind, null, null, options);
    }

    // ---- Opciones de texto (kind 4): el servidor solo manda (conjunto, extra); cada cliente arma los textos
    internal const int ChoiceSetDagaz = 1, ChoiceSetNumber = 2, ChoiceSetDeck = 3, ChoiceSetDiscard = 4, ChoiceSetDevilDeal = 5;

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
            else if (extra == 1) { title = "Forever Alone\n<size=60%>Elige un mazo: mira la carta de su cima</size>"; waitText = "está eligiendo un mazo para mirar..."; }
            else { title = "The Curse\n<size=60%>Elige un mazo: su carta de la cima va al descarte</size>"; waitText = "está eligiendo un mazo..."; }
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
        _cardDecision = new CardDecision { player = chooser, card = null, onPick = onPick, kind = 4, choiceSetId = setId, choiceExtra = extra, options = null, deadline = Time.unscaledTime + CardDecisionTimeoutSeconds };
        _cardDecision.choiceCountCache = labels.Length;
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(chooser, null, true);
        ShowCardDecisionLocal(chooser, null, 4, null, null, null, new[] { setId, extra });
    }

    /// <summary>Servidor/offline: 'chooser' elige UNO de 'options' (jugadores vivos). Los demás esperan; la cadena también. onPick recibe el índice, o -1 si se agota el tiempo.</summary>
    internal void BeginPlayerPick(PlayerData chooser, List<PlayerData> options, Action<int> onPick, int kind = 3)
    {
        if (chooser == null || options == null || options.Count == 0) { onPick?.Invoke(-1); return; }
        _cardDecision = new CardDecision { player = chooser, card = null, playerOptions = options, onPick = onPick, kind = kind, deadline = Time.unscaledTime + CardDecisionTimeoutSeconds };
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
        ItemBoardPicker.CancelIfActive();
        PlayerBoardPicker.CancelIfActive();
        DeckBoardPicker.CancelIfActive();
        DiscardPileBoardPicker.CancelIfActive();
        int count = d.kind == 4 ? d.choiceCountCache : d.itemOptions != null ? d.itemOptions.Count : d.options != null ? d.options.Count : (d.playerOptions != null ? d.playerOptions.Count : 0);
        if (d.kind == 14) { int ti = index / 100, mi = index % 100; if (index < 0 || ti >= d.swapTheirCount || mi >= d.options.Count - d.swapTheirCount) index = -1; }
        else if (index < 0 || index >= count) index = -1;
        if (index >= 0 && d.kind == 4) { BuildChoiceSet(d.choiceSetId, d.choiceExtra, out _, out _, out var en, out _); if (!en[index]) index = -1; } // una opción en gris no se puede elegir
        try { d.onPick(index); }
        catch (Exception ex) { Debug.LogError($"[Trinket] Error al responder la selección: {ex}"); }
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
            if (_cardDecision.itemOptions != null)
            {
                var iids = new int[_cardDecision.itemOptions.Count];
                for (int i = 0; i < iids.Length; i++) iids[i] = EncodeItemOption(_cardDecision.itemOptions[i].Key, _cardDecision.itemOptions[i].Value);
                return iids; // selección de objeto en el tablero: códigos (dueño, copia, cardId)
            }
            if (_cardDecision.playerOptions != null)
            {
                var pids = new int[_cardDecision.playerOptions.Count];
                for (int i = 0; i < pids.Length; i++) pids[i] = _cardDecision.playerOptions[i] != null ? _cardDecision.playerOptions[i].playerId : -1;
                return pids; // selección de jugador: ids de jugador, no de carta
            }
            if (_cardDecision.options == null) return Array.Empty<int>();
            int pre = _cardDecision.kind == 14 ? 1 : 0; // kind 14: el primer valor es cuántas cartas son del otro jugador
            var ids = new int[_cardDecision.options.Count + pre];
            if (pre == 1) ids[0] = _cardDecision.swapTheirCount;
            for (int i = 0; i < _cardDecision.options.Count; i++) ids[i + pre] = _cardDecision.options[i] != null ? _cardDecision.options[i].cardId : -1;
            return ids;
        }
    }

    private void ShowCardDecisionLocal(PlayerData player, CardData card, int kind, List<CardData> options = null, List<PlayerData> playerOptions = null, List<KeyValuePair<PlayerData, CardData>> itemOptions = null, int[] rawIds = null)
    {
        var ui = CardDecisionPromptUI.Instance;
        if (ui == null) return;
        if (IsLocalPlayer(player))
        {
            if (kind == 4 && rawIds != null && rawIds.Length >= 2)
            {
                BuildChoiceSet(rawIds[0], rawIds[1], out var ctitle, out var clabels, out var cenabled, out _);
                Sprite[] cicons = null;
                if (rawIds[0] == ChoiceSetNumber) // elegir el valor de un dado: caras de dado en vez de números
                {
                    cicons = new Sprite[clabels.Length];
                    for (int ci = 0; ci < cicons.Length; ci++) cicons[ci] = DiceFaceSprite(ci + 1);
                }
                if (rawIds[0] == ChoiceSetDiscard)
                {
                    // Elegir un descarte: directamente en el tablero, solo los que tienen carta
                    if (!DiscardPileBoardPicker.Begin(cenabled, "The Curse: elige un descarte", RequestAnswerCardPick)) RequestAnswerCardPick(-1);
                }
                else if (rawIds[0] == ChoiceSetDeck)
                {
                    // Elegir un mazo: directamente en el tablero (como Sleight of Hand)
                    string dprompt = rawIds[1] == 1 ? "Forever Alone: elige un mazo para mirar" : "The Curse: elige un mazo";
                    if (!DeckBoardPicker.Begin(dprompt, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
                }
                else ui.ShowChoice(ctitle, clabels, cenabled, RequestAnswerCardPick, cicons);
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
            else if ((kind == 8 || kind == 9 || kind == 10 || kind == 11 || kind == 17) && options != null)
            {
                string t = kind == 17 ? "Guppy's Head\n<size=60%>Elige la carta de Loot de tu mano que das</size>"
                    : kind == 8 ? "Incubus\n<size=60%>Mano del jugador: elige la carta que quieres a cambio (cancela para no intercambiar)</size>"
                    : kind == 9 ? "Incubus\n<size=60%>Elige la carta de tu mano que das a cambio</size>"
                    : kind == 10 ? "Incubus\n<size=60%>Elige la carta de tu mano que va sobre la cima del mazo de Loot</size>"
                    : "Forever Alone\n<size=60%>Elige la carta de Loot que descartas</size>";
                ui.ShowPicker(options, t, kind == 8 ? "No intercambiar" : null, RequestAnswerCardPick);
            }
            else if ((kind == 3 || kind == 5 || kind == 6 || kind == 7 || kind == 15 || kind == 18) && playerOptions != null)
            {
                string pprompt = kind == 5 ? "Dagaz: elige un jugador (se previene el próximo daño que reciba este turno)"
                    : kind == 6 ? "Incubus: elige un jugador para mirar su mano"
                    : kind == 7 ? "Forever Alone: elige a otro jugador para robarle 1¢"
                    : kind == 15 ? "Maldición: elige a qué jugador se la das"
                    : kind == 18 ? "Guppy's Head: elige a un jugador (te da una carta de Loot)"
                    : "Brimstone: elige a otro jugador (recibe 1 de daño)";
                if (!PlayerBoardPicker.Begin(playerOptions, pprompt, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else if (kind == 16 && itemOptions != null)
            {
                // Las maldiciones no tienen carta en el tablero: se elige entre sus cartas en un panel
                var curseCards = new List<CardData>();
                foreach (var kv in itemOptions) curseCards.Add(kv.Value);
                ui.ShowPicker(curseCards, "Dagaz\n<size=60%>Elige una maldición para destruirla</size>", "Cancelar", RequestAnswerCardPick);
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
            if (kind == 4 && rawIds != null && rawIds.Length >= 2) { BuildChoiceSet(rawIds[0], rawIds[1], out _, out _, out _, out var wt); ui.ShowWaiting($"{who} {wt}"); return; }
            ui.ShowWaiting(kind == 1 ? $"{who} está eligiendo qué objeto recargar..."
                : kind == 2 ? $"{who} está eligiendo qué objeto donar..."
                : kind == 3 ? $"{who} está eligiendo a quién hacer daño..."
                : kind == 5 ? $"{who} está eligiendo a quién proteger..."
                : kind == 6 ? $"{who} está eligiendo la mano de quién mirar..."
                : kind == 7 ? $"{who} está eligiendo a quién robarle 1¢..."
                : kind == 15 ? $"{who} está eligiendo a quién dar la maldición..."
                : kind == 18 ? $"{who} está eligiendo quién le da una carta de Loot..."
                : kind == 16 ? $"{who} está eligiendo qué maldición destruir..."
                : (kind == 8 || kind == 9 || kind == 14) ? $"{who} está intercambiando cartas de la mano (Incubus)..."
                : kind == 10 ? $"{who} está eligiendo una carta para poner sobre el mazo de Loot..."
                : kind == 11 ? $"{who} está eligiendo una carta de Loot para descartar..."
                : kind == 17 ? $"{who} está eligiendo qué carta de Loot dar (Guppy's Head)..."
                : kind == 13 ? $"{who} está eligiendo su objeto inicial (Eden)..."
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
        if (!open) { ui.Hide(); ItemBoardPicker.CancelIfActive(); PlayerBoardPicker.CancelIfActive(); DeckBoardPicker.CancelIfActive(); DiscardPileBoardPicker.CancelIfActive(); return; }
        if (player == null || (card == null && kind != 3 && kind != 4 && !(kind >= 5 && kind <= 16))) return;
        ShowCardDecisionLocal(player, card, kind, options, playerOptions, itemOptions, rawIds);
    }

    private void UpdateCardDecisionTimeout()
    {
        var d = _cardDecision;
        if (d == null || Time.unscaledTime <= d.deadline) return;
        if (d.onPick != null) AnswerCardPick(d.player, -1); else AnswerCardDecision(d.player, false);
    }

    /// <summary>Mueve la carta superior de un mazo al fondo (Golden Horseshoe). Solo servidor/offline; la copia de los clientes se corrige con el mirror de mazo.</summary>
    internal void MoveTopCardToBottom(DeckType deck)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        var list = GetDeck(deck);
        if (list == null || list.Count < 2) return;
        // Loot/Monstruo: la cima es el índice 0; Tesoro: el final (ver DrawCard)
        if (deck == DeckType.Treasure)
        {
            var top = list[list.Count - 1];
            list.RemoveAt(list.Count - 1);
            list.Insert(0, top);
        }
        else
        {
            var top = list[0];
            list.RemoveAt(0);
            list.Add(top);
        }
    }

    /// <summary>La carta de la cima de un mazo (sin sacarla), o null.</summary>
    internal CardData PeekTopCard(DeckType deck)
    {
        var list = GetDeck(deck);
        if (list == null || list.Count == 0) return null;
        return deck == DeckType.Treasure ? list[list.Count - 1] : list[0];
    }
}
