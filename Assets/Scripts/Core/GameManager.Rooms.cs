using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Habitaciones (cartas Room): una habitación activa boca arriba sobre el mazo de habitaciones afecta a TODOS los
/// jugadores. Entra al empezar la partida y cada vez que alguien la cambia (al morir un monstruo se le pregunta a quien
/// recibe la recompensa). Tipos: efecto de entrada, habilidades "$:" con costo, pasivas (Sack/Steam) y efecto al inicio
/// de turno. La lógica corre solo en el servidor (u offline); los clientes reflejan 'currentRoom' por red.
/// </summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- Estado

    private List<CardData> roomDeck = new List<CardData>();
    private List<CardData> roomDiscard = new List<CardData>();
    private CardData currentRoom;

    public CardData CurrentRoom => currentRoom;

    /// <summary>(habitación anterior, habitación nueva, esLaInicial). Se dispara en el servidor y en los clientes.</summary>
    public event Action<CardData, CardData, bool> OnRoomChanged;
    /// <summary>All Hallows' Eve: mientras está en juego, nadie puede ganar almas.</summary>
    public bool SoulGainBlocked => currentRoom != null && currentRoom.roomPassive == RoomPassive.NoSoulGain;
    /// <summary>Servidor: el mazo de habitaciones se rebarajó con el descarte (los clientes vacían su pila).</summary>
    public event Action OnRoomDeckReshuffled;
    /// <summary>Servidor: se abre (true) o se cierra (false) la consulta "¿pasar de habitación?" para ese jugador.</summary>
    public event Action<PlayerData, bool> OnRoomPromptChanged;

    private DeckConfiguration GetRoomDeckConfig()
    {
        if (roomDeckConfig == null) roomDeckConfig = Resources.Load<DeckConfiguration>("DeckConfigs/RoomDeckConfig");
        return roomDeckConfig;
    }

    // ---------------------------------------------------------------- Revelar / descartar

    /// <summary>Primera habitación de la partida (todos los procesos la sacan igual del mazo sincronizado).</summary>
    internal void RevealInitialRoom()
    {
        if (roomDeck.Count == 0) return;
        var room = roomDeck[0];
        roomDeck.RemoveAt(0);
        var old = currentRoom;
        currentRoom = room;
        ResetSocialGoalsFor(room);
        OnRoomChanged?.Invoke(old, room, true);
        if (!NetworkPrototypeHelper.IsRemoteClient) StartCoroutine(RunRoomEnterRoutine(room, 2.0f));
    }

    /// <summary>Voltea la siguiente habitación (solo servidor/offline). Si el mazo se acabó, rebaraja el descarte.</summary>
    public void RevealNextRoom()
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        if (roomDeck.Count == 0 && roomDiscard.Count > 0)
        {
            roomDeck.AddRange(roomDiscard);
            roomDiscard.Clear();
            ShuffleDeck(roomDeck);
            OnRoomDeckReshuffled?.Invoke();
            var top = UIRegistry.Instance != null && UIRegistry.Instance.TryGetDiscardPile(CardType.Room, out var pile) ? pile : null;
            if (top != null) top.RefreshTop();
        }
        if (roomDeck.Count == 0)
        {
            Debug.Log("[Rooms] No quedan habitaciones.");
            return;
        }
        var room = roomDeck[0];
        roomDeck.RemoveAt(0);
        var old = currentRoom;
        currentRoom = room;
        ResetSocialGoalsFor(room);
        OnRoomChanged?.Invoke(old, room, false);
        ApplyRoomAttackDuty(GetCurrentPlayer()); // Blood Lust / Blind Rage entran a mitad de turno
        ApplyMeekExtraAttack(GetCurrentPlayer()); // Might for the Meek
        StartCoroutine(RunRoomEnterRoutine(room, 1.0f));
    }

    /// <summary>Descarta la habitación actual y (por defecto) voltea la siguiente. Solo servidor/offline.</summary>
    public void DiscardCurrentRoom(bool revealNext = true)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        var old = currentRoom;
        if (old == null) return;
        if (SocialGoalsLocked) { Debug.Log($"[Rooms] {old.cardName}: no se puede descartar hasta completar {SocialGoalsNeeded} metas."); return; }
        roomDiscard.Add(old);
        OnCardDiscarded?.Invoke(null, old); // refresca la pila (y se refleja por red, ver NetworkGameBridge.Server_OnCardDiscarded)
        currentRoom = null;
        OnRoomChanged?.Invoke(old, null, false);
        RemoveRoomAttackDuty(old); // la vena de esa habitación ya no aplica
        if (revealNext) RevealNextRoom();
    }

    /// <summary>Clientes: el servidor cambió la habitación (null = ninguna). Idempotente con el revelado inicial.</summary>
    internal void Network_MirrorRoomChanged(CardData newRoom)
    {
        var old = currentRoom;
        if (old == null && newRoom == null) return;
        if (old != null && newRoom != null && old.cardId == newRoom.cardId) return;
        currentRoom = newRoom;
        OnRoomChanged?.Invoke(old, newRoom, false);
    }

    internal void Network_MirrorRoomDeckReshuffled()
    {
        roomDiscard.Clear();
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetDiscardPile(CardType.Room, out var pile) && pile != null) pile.RefreshTop();
    }

    // ---------------------------------------------------------------- Efectos de la habitación (entrada / inicio de turno / fin de turno)

    private IEnumerator RunRoomEnterRoutine(CardData room, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (room != currentRoom) yield break;
        if (room.roomOnEnterEffects == null || room.roomOnEnterEffects.Count == 0) yield break;
        DeclareRoomEffects(room, room.roomOnEnterEffects, $"{room.cardName}: entra en juego");
    }

    /// <summary>Apila los efectos de la habitación como un eslabón (dueño = jugador activo) para que los demás los vean y puedan responder.</summary>
    private void DeclareRoomEffects(CardData room, List<CardEffect> effects, string label)
    {
        var owner = GetCurrentPlayer();
        if (owner == null || room == null || effects == null) return;
        var link = new ChainLink { kind = ChainLinkKind.ItemAbility, owner = owner, card = room, abilityIndex = -1, label = label };
        link.resolve = () =>
        {
            foreach (var e in effects) e?.Execute(owner, room, this, null);
            return true;
        };
        PushChainLink(link);
    }

    /// <summary>Habitación activa: efectos de "al inicio del turno". Se llama tras el loot de inicio de turno (ver StartOfTurnEffectsRoutine).</summary>
    private void ProcessRoomTurnStart()
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        var room = currentRoom;
        if (room == null || room.roomOnTurnStartEffects == null || room.roomOnTurnStartEffects.Count == 0) return;
        var effects = new List<CardEffect>();
        foreach (var e in room.roomOnTurnStartEffects)
        {
            // Eden's Blessing: si el jugador activo no tiene objetos que re-rolear, no se activa
            if (e is RoomActionEffect rae && rae.mode == RoomActionEffect.Mode.EdensBlessing && RerollableItemsOf(GetCurrentPlayer()).Count == 0) continue;
            effects.Add(e);
        }
        if (effects.Count == 0) return;
        DeclareRoomEffects(room, effects, $"{room.cardName}: inicio de turno");
    }

    private void ProcessRoomEndOfTurn()
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        var room = currentRoom;
        if (room != null && room.roomDiscardAtEndOfTurn) DiscardCurrentRoom(true);
    }

    // ---------------------------------------------------------------- Modificadores pasivos

    /// <summary>Blessing of the Sack: 2 (recompensas dobles). Si no hay habitación así, 1.</summary>
    public int GetMonsterRewardMultiplier()
    {
        return currentRoom != null && currentRoom.roomPassive == RoomPassive.DoubleRewards ? 2 : 1;
    }

    public const int BaseTreasurePrice = 10;

    /// <summary>Precio que paga 'buyer' por un tesoro (tienda o mazo): 10, o 5 si el jugador activo compra con Blessing of Steam.</summary>
    /// <summary>Precio de un tesoro. fromDeck = comprar la cima del mazo a ciegas: Blessing of Steam solo rebaja los objetos de la tienda.</summary>
    public int GetTreasurePrice(PlayerData buyer, bool fromDeck = false)
    {
        // Cada descuento de "5¢ menos" (la habitación y cada Steamy Sale!) parte el precio ACTUAL a la mitad, redondeando
        // hacia arriba: 10 -> 5 -> 3 -> 2 -> 1. Nunca llega a 0.
        int discounts = 0;
        if (!fromDeck && currentRoom != null && currentRoom.roomPassive == RoomPassive.ShopDiscount5 && (buyer == null || buyer == GetCurrentPlayer()))
            discounts++;
        if (!fromDeck) discounts += SteamySaleCount(buyer);
        if (IsPityFree(buyer, fromDeck)) return 0; // Pity for the Poor
        if (!fromDeck && CreditCardActive) return 0; // Credit Card: el primer objeto de la tienda de este turno
        int price = BaseTreasurePrice;
        if (!fromDeck) price = Mathf.Max(1, price - KeepersBargainDiscount(buyer)); // Keeper's Bargain: -3¢ ANTES de los descuentos a la mitad (10 → 7 → 4)
        for (int i = 0; i < discounts; i++) price = (price + 1) / 2;
        return Mathf.Max(1, price);
    }

    // ---------------------------------------------------------------- Habilidades "$:" de la habitación

    public bool CanUseRoomAbility(PlayerData p, int abilityIndex)
    {
        if (p == null || currentRoom == null || currentRoom.abilities == null) return false;
        if (abilityIndex < 0 || abilityIndex >= currentRoom.abilities.Count) return false;
        var a = currentRoom.abilities[abilityIndex];
        if (a == null) return false;
        if (!IsOwnersActionPhase(p)) return false; // solo el jugador activo, en su fase de acción
        if (ChainBlocksPlays) return false;
        if (FamineBlocksAbility(p)) return false; // Shadow of Famine
        switch (a.costType)
        {
            case ItemActivationCostType.None: break;
            case ItemActivationCostType.PayCoins: if (p.coins < a.costAmount) return false; break;
            case ItemActivationCostType.PayHealth: if (p.health < a.costAmount || p.health <= 0) return false; break; // se puede morir pagando (Blood Donation); nunca se previene
            case ItemActivationCostType.DiscardLoot: if (LootInHand(p).Count < Mathf.Max(1, a.costAmount)) return false; break; // Bomb Bum
            default: return false;
        }
        if (a.effects != null)
        {
            foreach (var e in a.effects) if (e != null && !e.CanPlayNow(this, p)) return false;
        }
        return true;
    }

    /// <summary>
    /// Pagar vida (corazón rojo) como costo: quita vida directamente; ningún escudo ni efecto lo previene (Yum Heart, Dagaz, The Dead Cat...).
    /// Nunca cuenta como recibir daño (Abaddon, Fanny Pack...): el parámetro countsAsDamage se ignora.
    /// </summary>
    private void PayHealthCost(PlayerData p, int amount, bool countsAsDamage)
    {
        ChangePlayerHealth(p, -amount, preventable: false, countsAsDamage: false); // pagar vida NUNCA cuenta como daño (regla del usuario): solo "recibe X daño" lo es
    }

    public string ExplainRoomAbility(PlayerData p, int abilityIndex)
    {
        if (p == null) return "jugador nulo";
        if (currentRoom == null) return "no hay habitación";
        if (currentRoom.abilities == null || abilityIndex < 0 || abilityIndex >= currentRoom.abilities.Count) return $"la habitación no tiene la habilidad {abilityIndex}";
        if (!IsOwnersActionPhase(p)) return $"no es la fase de acción del jugador (fase={currentPhase}, turno de {GetCurrentPlayer()?.playerName}, vida={p.health})";
        if (ChainBlocksPlays) return "una cadena se está resolviendo (sin ventana abierta)";
        var a = currentRoom.abilities[abilityIndex];
        if (a.costType == ItemActivationCostType.PayCoins && p.coins < a.costAmount) return $"monedas insuficientes ({p.coins}/{a.costAmount})";
        if (a.costType == ItemActivationCostType.PayHealth && (p.health < a.costAmount || p.health <= 0)) return $"vida insuficiente ({p.health}/{a.costAmount})";
        if (a.costType == ItemActivationCostType.DiscardLoot && LootInHand(p).Count < Mathf.Max(1, a.costAmount)) return "no tiene cartas de Loot para descartar";
        return "algún efecto no se puede jugar ahora";
    }

    /// <summary>Servidor/offline: el jugador activo usa la habilidad 'abilityIndex' de la habitación (paga al declarar, efecto al resolver).</summary>
    public void RequestUseRoomAbility(PlayerData p, int abilityIndex)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        if (!CanUseRoomAbility(p, abilityIndex))
        {
            Debug.LogWarning($"[Rooms][DIAG] Habilidad {abilityIndex} rechazada: {ExplainRoomAbility(p, abilityIndex)}");
            return;
        }
        Debug.Log($"[Rooms][DIAG] {p.playerName} usa la habilidad {abilityIndex} de {currentRoom.cardName}");
        var room = currentRoom;
        var ability = room.abilities[abilityIndex];
        if (ability.costType == ItemActivationCostType.DiscardLoot)
        {
            StartCoroutine(Busy(RoomDiscardCostRoutine(p, room, abilityIndex))); // Bomb Bum: elige qué carta descarta y luego se apila
            return;
        }
        switch (ability.costType)
        {
            case ItemActivationCostType.PayCoins: PayCoins(p, ability.costAmount); break;
            case ItemActivationCostType.PayHealth: PayHealthCost(p, ability.costAmount, ability.healthCostCountsAsDamage); break;
        }
        PushRoomAbilityLink(p, room, abilityIndex, null);
    }

    /// <summary>Carta de Loot descartada para pagar la habilidad de la habitación que se está resolviendo (Bomb Bum mira su nombre).</summary>
    internal CardData RoomCostDiscard { get; private set; }

    private void PushRoomAbilityLink(PlayerData p, CardData room, int abilityIndex, CardData discarded)
    {
        var ability = room.abilities[abilityIndex];
        OnAbilityActivatedForRooms(p, room); // Shadow of Famine
        var link = new ChainLink
        {
            kind = ChainLinkKind.ItemAbility, owner = p, card = room, abilityIndex = abilityIndex,
            label = string.IsNullOrEmpty(ability.label) ? room.cardName : $"{room.cardName}: {ability.label}"
        };
        link.resolve = () =>
        {
            RoomCostDiscard = discarded;
            try
            {
                if (ability.effects != null)
                {
                    foreach (var e in ability.effects) e?.Execute(p, room, this, null);
                }
            }
            finally { RoomCostDiscard = null; }
            return true;
        };
        PushChainLink(link);
    }

    /// <summary>Acción de la UI local: en un cliente remoto viaja por RPC; en el host/offline se aplica directo para el jugador activo.</summary>
    public void UseRoomAbilityFromUI(int abilityIndex)
    {
        Debug.Log($"[Rooms][DIAG] Clic en habilidad {abilityIndex} de la habitación (cliente remoto={NetworkPrototypeHelper.IsRemoteClient})");
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.RequestRoomAbilityServerRpc(abilityIndex);
        else RequestUseRoomAbility(GetCurrentPlayer(), abilityIndex);
    }

    // ---------------------------------------------------------------- "¿Pasar de habitación?" al morir un monstruo

    private class RoomPrompt
    {
        public PlayerData player;
        public float deadline;
        public bool shown;
        public bool timerPaused;
    }
    private RoomPrompt _roomPrompt;
    private const float RoomPromptTimeoutSeconds = GameClock.NoLimit;

    public bool IsRoomPromptOpen => _roomPrompt != null;
    public PlayerData RoomPromptPlayer => _roomPrompt != null ? _roomPrompt.player : null;

    /// <summary>MonsterSlotManager.DefeatMonster: murió un monstruo; 'rewardPlayer' recibe la recompensa y decide si cambia la habitación.</summary>
    internal void OnMonsterKilled(PlayerData rewardPlayer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        FireMonsterDiedTriggers(); // The Midas Touch
        FireBookOfVirtuesKill(rewardPlayer); // Book of Virtues: tú y otro jugador lootean 1
        FireLootOnKill(rewardPlayer); // Ceremonial Blade: lootea 1
        FireBerserkKill(rewardPlayer); // Berserk: +1♥ hasta el final del turno
        AddBonusSoulCounter(BonusSoulCondition.KillCounters); // Soul of Lust
        FireHeadOfKeeper(rewardPlayer, 2, "mató a un monstruo"); // Head of the Keeper
        FireRoomMonsterDied(rewardPlayer); // Challenge Room / Conjoined Twin
        FireMirrorMonsterDied(); // The Mirror (pagado este turno)
        AddSocialGoal(1); // Social Goals: mata 3 monstruos
        if (rewardPlayer == null || currentRoom == null) return;
        if (_killIsItemMonster) return; // The Revenant es un objeto: matarlo no deja pasar de habitación
        if (IsRoomMonsterDying(currentRoom)) return; // Gus acaba de morir: ya se revela otra habitación sola
        if (rewardPlayer.health <= 0) return; // ya está muerto: se mantiene la habitación actual
        if (currentRoom.roomDiscardAtEndOfTurn) return; // las habitaciones que se descartan al final del turno no se pueden cambiar
        if (SocialGoalsActive) return; // Social Goals: no se puede pasar hasta completar 4 metas, y al completarlas se descarta sola
        if (_roomPrompt != null) return; // ya hay una consulta abierta: cubre esta muerte también
        var prompt = new RoomPrompt { player = rewardPlayer, deadline = float.MaxValue };
        _roomPrompt = prompt; // bloquea el fin de turno desde ya
        StartCoroutine(ShowRoomPromptRoutine(prompt));
    }

    private IEnumerator ShowRoomPromptRoutine(RoomPrompt prompt)
    {
        yield return new WaitForSeconds(1.3f); // deja ver la recompensa
        // Esperar a que termine la cadena (y su panel) y cualquier tirada: la consulta no debe aparecer en medio de los efectos
        // También espera a que se vean TODAS las recompensas (tesoros uno tras otro, alma global) y cualquier elección abierta.
        // Tiene que estar todo quieto 0,5 s seguidos: entre un efecto y el siguiente hay frames "libres" que antes dejaban colarse la consulta.
        float waited = 0f, calm = 0f;
        while (waited < 45f && calm < 0.5f)
        {
            // Murió mientras se resolvían los efectos (p.ej. el monstruo al morir le hizo daño): no se pregunta, se mantiene la habitación
            if (prompt.player == null || prompt.player.health <= 0) { if (_roomPrompt == prompt) CloseRoomPrompt(); yield break; }
            bool busy = RoomPromptBusy();
            calm = busy ? 0f : calm + GameClock.DeltaTime;
            waited += GameClock.DeltaTime;
            yield return null;
        }
        if (_roomPrompt != prompt) yield break;
        if (currentRoom == null || prompt.player == null || prompt.player.health <= 0) { CloseRoomPrompt(); yield break; }
        PauseTurnTimer();
        prompt.timerPaused = true;
        prompt.shown = true;
        prompt.deadline = GameClock.Now + RoomPromptTimeoutSeconds;
        OnRoomPromptChanged?.Invoke(prompt.player, true);
        if (RoomChangePromptUI.Instance != null)
        {
            if (IsLocalPlayer(prompt.player)) RoomChangePromptUI.Instance.Show(currentRoom.cardName);
            else RoomChangePromptUI.Instance.ShowWaiting(prompt.player.playerName);
        }
    }

    /// <summary>¿Hay algo en curso (cadena, tirada, recompensas, elección) que impide preguntar si se cambia la habitación?</summary>
    private bool RoomPromptBusy() =>
        Chain.IsRunning || Chain.IsResolving || Chain.IsWindowOpen || IsDiceRolling || (ChainUI.Instance != null && ChainUI.Instance.IsActive)
        || _deathPenaltyInProgress || RewardsStillShowing() || IsCardDecisionOpen || _charEffectBusy > 0
        || (isInCombat && combatSlot != null && combatSlot.IsRoomSlot); // combatiendo contra Gus: se pregunta cuando termine ese combate

    /// <summary>La consulta ya estaba en pantalla y empezó una cadena (se jugó una carta, se activó algo): se oculta y vuelve a salir al terminar.</summary>
    private void SuspendRoomPrompt(RoomPrompt pr)
    {
        if (pr == null || !pr.shown) return;
        pr.shown = false;
        if (pr.timerPaused) { pr.timerPaused = false; ResumeTurnTimer(); }
        OnRoomPromptChanged?.Invoke(pr.player, false);
        if (RoomChangePromptUI.Instance != null) RoomChangePromptUI.Instance.Hide();
        StartCoroutine(ShowRoomPromptRoutine(pr));
    }

    private void CloseRoomPrompt()
    {
        var pr = _roomPrompt;
        if (pr == null) return;
        _roomPrompt = null;
        if (pr.timerPaused) ResumeTurnTimer();
        if (pr.shown) OnRoomPromptChanged?.Invoke(pr.player, false);
        if (RoomChangePromptUI.Instance != null) RoomChangePromptUI.Instance.Hide();
    }

    /// <summary>Servidor/offline: respuesta del jugador a la consulta.</summary>
    internal void AnswerRoomChange(PlayerData p, bool yes)
    {
        var pr = _roomPrompt;
        if (pr == null || !pr.shown || pr.player != p) return;
        if (RoomPromptBusy()) { SuspendRoomPrompt(pr); return; } // no se cambia la habitación con la cadena sin resolver
        CloseRoomPrompt();
        if (yes && !IsRoomMonsterDying(currentRoom)) DiscardCurrentRoom(true); // Gus (habitación atacable) también se descarta así; si ya murió, se revela otra sola
    }

    /// <summary>Acción de la UI local (botones Sí/No).</summary>
    public void RequestAnswerRoomChange(bool yes)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.AnswerChangeRoomServerRpc(yes);
        else if (_roomPrompt != null) AnswerRoomChange(_roomPrompt.player, yes);
    }

    private void UpdateRoomPromptTimeout()
    {
        var pr = _roomPrompt;
        if (pr != null && pr.player != null && pr.player.health <= 0) { CloseRoomPrompt(); return; } // murió con la consulta abierta: se mantiene la habitación
        if (pr != null && pr.shown && RoomPromptBusy()) { SuspendRoomPrompt(pr); return; }
        if (pr != null && pr.shown && GameClock.Now > pr.deadline) AnswerRoomChange(pr.player, false);
    }

    // ---------------------------------------------------------------- Operaciones masivas que usan los efectos de habitación

    /// <summary>¿Este proceso muestra la mano de 'p' en su PlayerHandUI? (red: el jugador local; offline: el jugador actual)</summary>
    private bool ShowsHandOf(PlayerData p)
    {
        if (p == null) return false;
        if (NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.LocalPlayerIndex >= 0) return p.playerId == NetworkGameBridge.Instance.LocalPlayerIndex;
        return p == GetCurrentPlayer();
    }

    /// <summary>Descarta toda la mano de 'p' (con el mismo espejo de red que las penalizaciones de muerte).</summary>
    internal void DiscardHandOf(PlayerData p)
    {
        if (p == null) return;
        var cards = new List<CardData>(p.hand);
        foreach (var c in cards)
        {
            if (c == null) continue;
            Vector3? startPos = TryGetPlayerHandWorldPosition(p);
            int handIndex = p.hand.IndexOf(c);
            DiscardCard(p, c);
            OnDeathPenaltyLootDiscarded?.Invoke(p, c, handIndex); // saca la carta de la mano espejada en los clientes
            if (!IsLocalPlayer(p))
            {
                if (startPos.HasValue) AnimateItemToDiscard(c, p, startPos.Value, 0.2f);
                else ResumeDiscardVisuals(c.cardType, refreshNow: true);
            }
        }
    }

    /// <summary>Servidor: se reparte una carta de Loot (solo visual) hacia 'PlayerData'; los clientes ajenos animan el vuelo del dorso.</summary>
    public event Action<PlayerData> OnLootDealVisual;

    /// <summary>'p' roba 'count' cartas de Loot, de una en una (cada una vuela del mazo a su mano).</summary>
    internal void GiveLootCards(PlayerData p, int count)
    {
        if (p == null || count <= 0) return;
        DealLootCards(new List<PlayerData> { p }, count);
    }

    /// <summary>Todos los jugadores empezando por el activo y siguiendo el orden de turnos.</summary>
    internal List<PlayerData> PlayersInTurnOrder()
    {
        var list = new List<PlayerData>();
        if (players == null || players.Count == 0) return list;
        int start = Mathf.Clamp(currentPlayerIndex, 0, players.Count - 1);
        for (int i = 0; i < players.Count; i++) list.Add(players[(start + i) % players.Count]);
        return list;
    }

    /// <summary>
    /// Reparte 'count' cartas de Loot a cada jugador de 'targets', en rondas: una carta a cada uno a la vez, luego la siguiente.
    /// Cada carta sale del mazo de Loot y vuela a la mano de su dueño.
    /// </summary>
    internal void DealLootCards(List<PlayerData> targets, int count)
    {
        if (targets == null || targets.Count == 0 || count <= 0) return;
        StartCoroutine(Busy(DealLootRoutine(new List<PlayerData>(targets), count))); // retiene la cadena hasta que lleguen las cartas
        foreach (var t in targets) FireLaserEye(t); // Laser Eye!: una vez por efecto de lootear

    }

    // Reparto de Loot en curso: el revelado de un tesoro espera a que termine (y el reparto espera al revelado) para no verse a la vez
    private static int s_lootDealCount;
    internal static bool LootDealActive => s_lootDealCount > 0;

    private IEnumerator DealLootRoutine(List<PlayerData> targets, int count)
    {
        // Si se está revelando un tesoro (6: "gana un tesoro y lootea 1", recompensa de un monstruo...), primero termina esa animación
        yield return new WaitForSeconds(0.12f);
        float tw = 0f;
        while ((TreasureRevealActive || _treasureGrantsPending > 0) && tw < 10f) { tw += GameClock.DeltaTime; yield return null; }
        s_lootDealCount++;
        try { yield return StartCoroutine(DealLootRoutineInner(targets, count)); }
        finally { s_lootDealCount = Mathf.Max(0, s_lootDealCount - 1); }
    }

    private IEnumerator DealLootRoutineInner(List<PlayerData> targets, int count)
    {
        float interval = slideDuration + 0.12f;
        // Two of Clubs: el jugador elegido lootea el doble (por cada copia)
        var counts = new Dictionary<PlayerData, int>();
        int rounds = 0;
        foreach (var p in targets) { if (p == null) continue; int n = count * LootMultiplier(p); counts[p] = n; rounds = Mathf.Max(rounds, n); }
        for (int i = 0; i < rounds; i++)
        {
            foreach (var p in targets)
            {
                if (p == null || !counts.TryGetValue(p, out var need) || i >= need) continue;
                var c = DrawCard(DeckType.Loot, p);
                if (c == null) continue;
                if (ShowsHandOf(p)) AddCardToCurrentHandUIWithAnimation(c, p); // mi mano: la carta vuela y se inserta
                else FlyLootCardVisual(p);         // mano ajena: solo el vuelo del dorso hacia su tablero
                OnLootDealVisual?.Invoke(p);       // los clientes que no son dueños también ven el vuelo (también cuando la carta es del host)
            }
            yield return new WaitForSeconds(interval);
            float rw = 0f;
            while (rw < 1.5f && isDrawing) { rw += GameClock.DeltaTime; yield return null; } // espera a que termine el vuelo antes de la siguiente ronda
        }
    }

    /// <summary>
    /// Objetos con "+N♥" (Breakfast...): suma/resta su bonus a la vida máxima de cada jugador. Cada proceso lo deriva de los
    /// objetos que ve (la vida máxima no viaja por red); solo el servidor (u offline) cura al ganar vida máxima.
    /// </summary>
    /// <summary>Frame en que la vida bajó solo porque bajó la vida máxima (fin de un bufo de vida): el audio no lo trata como daño.</summary>
    public int MaxHealthClampFrame { get; private set; } = -1;

    private void ReconcilePassiveMaxHealth()
    {
        if (players == null) return;
        bool authority = !NetworkPrototypeHelper.IsRemoteClient;
        foreach (var p in players)
        {
            if (p == null) continue;
            int bonus = 0;
            foreach (var it in p.passiveItems) bonus += MaxHealthBonusOf(it);
            foreach (var it in p.activeItems) bonus += MaxHealthBonusOf(it);
            bonus += p.tempHealthBonus; // The Lovers / The Chariot: +N♥ hasta el final del turno
            bonus += RoomMaxHealthBonusOf(p); // Maggy's Blessing
            int delta = bonus - p.maxHealthBonusApplied;
            if (delta == 0) continue;
            p.maxHealthBonusApplied = bonus;
            p.maxHealth += delta;
            if (authority && delta > 0 && p.health > 0) p.health += delta; // la vida ganada también se cura
            if (p.health > p.maxHealth) { p.health = p.maxHealth; MaxHealthClampFrame = Time.frameCount; } // se acabó un "+N♥": no es daño (sin sonido de golpe)
            OnPlayerHealthChanged?.Invoke(p, p.health); // el servidor lo replica a los clientes; en un cliente solo refresca la UI
        }
    }

    private static int MaxHealthBonusOf(CardData item)
    {
        if (item == null || item.silenced) return 0; // Dead Weight: silenciado
        int n = item.maxHealthPerCounter > 0 ? item.maxHealthPerCounter * item.counters : 0; // Hypercoagulation: +1♥ por contador
        if (item.passiveModifiers == null) return n;
        foreach (var m in item.passiveModifiers)
            if (m != null && m.modifierType == PassiveModifierType.StatModifier && m.statType == StatType.MaxHealth) n += m.modifierValue;
        return n;
    }

    /// <summary>Boomerang: 'thief' le roba una carta de Loot al azar a 'victim' (sale de su mano y entra en la del ladrón).</summary>
    internal bool StealRandomLoot(PlayerData thief, PlayerData victim)
    {
        if (thief == null || victim == null || thief == victim) return false;
        if (victim.hand == null || victim.hand.Count == 0) { Debug.Log($"[Boomerang] {victim.playerName} no tiene cartas de Loot."); return false; }
        var c = victim.hand[UnityEngine.Random.Range(0, victim.hand.Count)];
        StartCoroutine(Busy(StealRandomLootRoutine(thief, victim, c)));
        return true;
    }

    /// <summary>La carta vuela de la mano de la víctima a la del ladrón (misma animación que Incubus), y la cadena espera a que llegue.</summary>
    private IEnumerator StealRandomLootRoutine(PlayerData thief, PlayerData victim, CardData c)
    {
        RemoveFromHand(victim, c);
        OnHandToHandFlight?.Invoke(victim.playerId, thief.playerId);
        PlayHandToHandFlight(victim.playerId, thief.playerId);
        yield return new WaitForSeconds(HandFlightWait);
        AddToHand(thief, c);
    }

    /// <summary>
    /// Dice Room / I Am Error: descarta la mano (de golpe) y reparte 'lootCount' cartas de una en una.
    /// onlyPlayer != null → solo ese jugador (el que tiró el dado); null → todos, en rondas simultáneas.
    /// </summary>
    internal void DiscardHandAndLootAll(int lootCount, PlayerData onlyPlayer = null)
    {
        var targets = onlyPlayer != null ? new List<PlayerData> { onlyPlayer } : PlayersInTurnOrder();
        StartCoroutine(DiscardThenDealRoutine(targets, lootCount));
    }

    /// <summary>1) descarta toda la mano (vuelan al descarte), 2) espera a que terminen los vuelos, 3) reparte ronda por ronda.</summary>
    private IEnumerator DiscardThenDealRoutine(List<PlayerData> targets, int lootCount)
    {
        int discarded = 0;
        foreach (var p in targets)
        {
            if (p == null) continue;
            discarded += p.hand.Count;
            DiscardHandOf(p);
        }
        if (discarded > 0)
        {
            yield return new WaitForSeconds(slideDuration + 0.25f);
            float waited = 0f;
            while (waited < 3f && ShouldSuppressDiscardVisuals(CardType.Loot)) { waited += GameClock.DeltaTime; yield return null; }
            yield return new WaitForSeconds(0.2f);
        }
        foreach (var p in targets) if (p != null) OnHandCountChanged?.Invoke(p); // abanico de mini-cartas del tablero al día
        // Asegura que la mano visible coincida con los datos (sin cartas fantasma) antes de repartir las nuevas
        foreach (var p in targets) if (p != null && ShowsHandOf(p)) RebuildHandUIForPlayer(p);
        yield return DealLootRoutine(targets, lootCount);
    }

    /// <summary>I Am Error (1-2): un monstruo de la mesa (al azar) va al descarte y se reemplaza con la cima del mazo.</summary>
    internal void ReplaceRandomMonster()
    {
        var mgr = MonsterSlotManager.Instance;
        if (mgr == null) return;
        var candidates = new List<MonsterSlot>();
        foreach (var s in mgr.GetAllSlots()) if (s != null && s.HasMonster() && !s.IsSpecialSlot) candidates.Add(s);
        if (candidates.Count == 0) return;
        ReplaceMonsterInSlot(mgr, candidates[UnityEngine.Random.Range(0, candidates.Count)]);
    }

    /// <summary>El monstruo del slot va al descarte y el slot se repone con la cima del mazo de monstruos.</summary>
    private void ReplaceMonsterInSlot(MonsterSlotManager mgr, MonsterSlot slot)
    {
        if (slot == null || slot.IsSpecialSlot) return; // Gus: no se le saca de su espacio
        var old = slot.GetMonsterData();
        bool wasOverlay = false;
        try { wasOverlay = slot.HasOverlay(); } catch { wasOverlay = false; }
        DiscardMonster(old, slot.transform.position);
        if (wasOverlay)
        {
            slot.RemoveTopMonsterOnly();
        }
        else
        {
            slot.ClearMonster();
            NotifyMonsterSlotContentChanged(slot);
            StartCoroutine(RefillSlotAfterDiscardRoutine(mgr, slot)); // el nuevo aparece cuando el viejo ya llegó al descarte
            return;
        }
        NotifyMonsterSlotContentChanged(slot);
    }

    private IEnumerator RefillSlotAfterDiscardRoutine(MonsterSlotManager mgr, MonsterSlot slot)
    {
        yield return new WaitForSeconds(0.75f);
        if (slot == null || mgr == null || slot.HasMonster()) yield break;
        mgr.DrawMonsterToSlot(slot);
        NotifyMonsterSlotContentChanged(slot);
    }

    /// <summary>Un objeto de 'p' va a su descarte (con animación y espejo de red). The Dead Cat al quedarse sin contadores.</summary>
    internal void DiscardOwnedItem(PlayerData p, CardData item)
    {
        if (p == null || item == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (!p.activeItems.Contains(item) && !p.passiveItems.Contains(item)) return; // ya no lo tiene (lo robaron/destruyeron)
        if (TryChestInstead(p, item)) return; // The Chest: se vuelve un alma en vez de destruirse
        Vector3 itemWorldPos = Vector3.zero;
        PlayerBoardDisplay board = null;
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var b) && b != null)
        {
            board = b;
            itemWorldPos = GetItemWorldPositionBeforeRemoval(board, item);
        }
        if (!p.activeItems.Remove(item)) p.passiveItems.Remove(item);
        if (board != null) board.ForceRefreshItems();
        ResetItemForPlay(item);
        SuppressDiscardVisuals(ItemDiscardType(item));
        GetDiscardPile(ItemDiscardType(item)).Add(item);
        OnCardDiscarded?.Invoke(p, item);
        OnDeathPenaltyItemDiscarded?.Invoke(p, item, itemWorldPos);
        AnimateItemToDiscard(item, p, itemWorldPos);
    }

    internal void RunAfterDelay(float seconds, Action then) => StartCoroutine(RunAfterDelayRoutine(seconds, then));
    private IEnumerator RunAfterDelayRoutine(float seconds, Action then) { yield return new WaitForSeconds(seconds); then?.Invoke(); }

    /// <summary>I Am Error (3-4): un objeto no eterno de 'p' (al azar) se destruye y recibe el tope del mazo de tesoros.</summary>
    internal void RerollRandomItem(PlayerData p)
    {
        if (p == null) return;
        var candidates = new List<CardData>();
        foreach (var c in p.activeItems) if (c != null && !c.isEternal && !c.hiddenCurse && c.cardType != CardType.Soul) candidates.Add(c);
        foreach (var c in p.passiveItems) if (c != null && !c.isEternal && !c.hiddenCurse && c.cardType != CardType.Soul) candidates.Add(c);
        if (candidates.Count == 0) return;
        var item = candidates[UnityEngine.Random.Range(0, candidates.Count)];
        if (TryChestInstead(p, item)) { GrantTreasureToPlayer(p); return; } // The Chest: no se destruye (se vuelve alma); el tesoro nuevo llega igual

        Vector3 itemWorldPos = Vector3.zero;
        PlayerBoardDisplay board = null;
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var b) && b != null)
        {
            board = b;
            itemWorldPos = GetItemWorldPositionBeforeRemoval(board, item);
        }
        if (!p.activeItems.Remove(item)) p.passiveItems.Remove(item);
        if (board != null) board.ForceRefreshItems();

        SuppressDiscardVisuals(ItemDiscardType(item));
        GetDiscardPile(ItemDiscardType(item)).Add(item);
        OnCardDiscarded?.Invoke(p, item);
        OnDeathPenaltyItemDiscarded?.Invoke(p, item, itemWorldPos); // espejo de red: lo saca de la lista en los demás procesos
        AnimateItemToDiscard(item, p, itemWorldPos);

        GrantTreasureToPlayer(p); // (esta ya hace esperar a la cadena el vuelo de la carta nueva)
    }
}
