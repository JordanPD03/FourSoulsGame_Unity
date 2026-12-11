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
    internal bool FireTrigger(TriggerEvent ev, PlayerData subject, TriggerContext ctx = null, bool onlyReplacing = false)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || subject == null || subject.passiveItems == null) return false;
        bool any = false;
        BeginChainBatch();
        try
        {
            foreach (var item in new List<CardData>(subject.passiveItems))
            {
                if (item == null || item.passiveTriggers == null) continue;
                foreach (var trig in item.passiveTriggers)
                {
                    if (trig == null || trig.trigger != ev || trig.effects == null || trig.effects.Count == 0) continue;
                    if (trig.replacesGain != onlyReplacing) continue; // los reemplazos van por TryBeginCoinReplacement; los demás, por el camino normal
                    if (trig.onlyOnOwnTurn && subject != GetCurrentPlayer()) continue;
                    if (trig.oncePerTurn && item.triggerSpent) continue;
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
        return true;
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

        bool applied = false;
        var ctx = new TriggerContext { amount = amount };
        ctx.applyGain = final =>
        {
            if (applied) return;
            applied = true;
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
        FireTrigger(TriggerEvent.OnStartOfTurn, player);
        ProcessRoomTurnStart();
    }

    // ---------------------------------------------------------------- Consulta Sí/No sobre una carta (Golden Horseshoe)

    private class CardDecision
    {
        public PlayerData player;
        public CardData card;
        public Action<bool> onAnswer;
        public float deadline;
        public int kind; // 0 = Golden Horseshoe (Sí/No), 1 = elegir un objeto a recargar (The Left Hand), 2 = elegir un objeto a donar (Donation Machine), 3 = elegir un jugador
        public List<CardData> options; // solo en selecciones de cartas
        public List<PlayerData> playerOptions; // solo en selecciones de jugador (kind 3)
        public List<KeyValuePair<PlayerData, CardData>> itemOptions; // selecciones de objeto EN EL TABLERO (kinds 1 y 2): (dueño, objeto)
        public Action<int> onPick;     // solo en selecciones: índice elegido, o -1 si no elige ninguna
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

    /// <summary>Servidor/offline: 'chooser' elige UNO de 'options' (jugadores vivos). Los demás esperan; la cadena también. onPick recibe el índice, o -1 si se agota el tiempo.</summary>
    internal void BeginPlayerPick(PlayerData chooser, List<PlayerData> options, Action<int> onPick)
    {
        if (chooser == null || options == null || options.Count == 0) { onPick?.Invoke(-1); return; }
        _cardDecision = new CardDecision { player = chooser, card = null, playerOptions = options, onPick = onPick, kind = 3, deadline = Time.unscaledTime + CardDecisionTimeoutSeconds };
        PauseTurnTimer();
        OnCardDecisionChanged?.Invoke(chooser, null, true);
        ShowCardDecisionLocal(chooser, null, 3, null, options);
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
        int count = d.itemOptions != null ? d.itemOptions.Count : d.options != null ? d.options.Count : (d.playerOptions != null ? d.playerOptions.Count : 0);
        if (index < 0 || index >= count) index = -1;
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
            var ids = new int[_cardDecision.options.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = _cardDecision.options[i] != null ? _cardDecision.options[i].cardId : -1;
            return ids;
        }
    }

    private void ShowCardDecisionLocal(PlayerData player, CardData card, int kind, List<CardData> options = null, List<PlayerData> playerOptions = null, List<KeyValuePair<PlayerData, CardData>> itemOptions = null)
    {
        var ui = CardDecisionPromptUI.Instance;
        if (ui == null) return;
        if (IsLocalPlayer(player))
        {
            if (kind == 3 && playerOptions != null)
            {
                var sprites = new List<Sprite>();
                foreach (var po in playerOptions)
                {
                    Sprite sp = null;
                    if (po != null && UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(po.playerId, out var pb) && pb != null && pb.characterCardRenderer != null) sp = pb.characterCardRenderer.sprite;
                    sprites.Add(sp);
                }
                ui.ShowPicker(sprites, "Brimstone\n<size=60%>Elige a otro jugador: recibe 1 de daño</size>", null, RequestAnswerCardPick);
            }
            else if ((kind == 1 || kind == 2) && itemOptions != null)
            {
                string prompt = kind == 1 ? "Elige un objeto para recargar (clic derecho: ninguno)" : "Elige el objeto que vas a dar (clic derecho: cancelar)";
                if (!ItemBoardPicker.Begin(itemOptions, prompt, RequestAnswerCardPick)) RequestAnswerCardPick(-1);
            }
            else ui.Show(card, "Golden Horseshoe\n<size=60%>¿Poner esta carta en el fondo del mazo?</size>", "Al fondo", "Dejarla", RequestAnswerCardDecision);
        }
        else
        {
            string who = player.playerName;
            ui.ShowWaiting(kind == 1 ? $"{who} está eligiendo qué objeto recargar..."
                : kind == 2 ? $"{who} está eligiendo qué objeto donar..."
                : kind == 3 ? $"{who} está eligiendo a quién hacer daño..."
                : $"{who} está mirando la cima del mazo de Tesoros...");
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
    internal void Network_MirrorCardDecision(PlayerData player, CardData card, bool open, int kind = 0, List<CardData> options = null, List<PlayerData> playerOptions = null, List<KeyValuePair<PlayerData, CardData>> itemOptions = null)
    {
        var ui = CardDecisionPromptUI.Instance;
        if (ui == null) return;
        if (!open) { ui.Hide(); ItemBoardPicker.CancelIfActive(); return; }
        if (player == null || (card == null && kind != 3)) return;
        ShowCardDecisionLocal(player, card, kind, options, playerOptions, itemOptions);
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
