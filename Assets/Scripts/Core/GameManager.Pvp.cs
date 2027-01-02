using DG.Tweening;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Battle Royale (atacar a otros jugadores), reemplazo de daño (Guppy's Hairball) y disparadores por muerte ajena (The Left Hand).
/// La lógica corre solo en el servidor (u offline); los clientes reflejan el estado por red.
/// </summary>
public partial class GameManager
{
    // Battle Royale: el atacado solo es golpeado con esta tirada o más (no hay evasión base de jugador)
    public const int BattleRoyaleHitRequirement = 3;

    private bool _nextRollIsAttack;                 // la próxima RollDice es una tirada de ATAQUE (combate o a un jugador)
    private bool pvpInProgress;                      // hay un ataque a un jugador en curso
    private bool _pvpRolling;                        // la tirada de ese ataque aún no se resolvió
    private readonly HashSet<int> _attackedThisTurn = new HashSet<int>(); // jugadores atacados en el turno actual (Battle Royale)

    public bool IsBattleRoyaleActive => currentRoom != null && currentRoom.roomPassive == RoomPassive.AttackPlayers;
    public bool IsPvpInProgress => pvpInProgress;
    public int PvpTargetId => _pvpTarget != null ? _pvpTarget.playerId : -1;
    public bool IsInCombatNow => isInCombat;

    // ---------------------------------------------------------------- Aviso local (solo en esta pantalla)
    // Por ahora los avisos NO se dibujan en pantalla (tapaban paneles y cartas): solo quedan en la consola.
    // Más adelante se reemplazarán por sonidos u otra forma menos invasiva.

    /// <summary>Aviso corto para esta pantalla (p.ej. "termina el combate antes de pasar el turno"). Hoy: solo log en la consola.</summary>
    public void ShowLocalHint(string message, float seconds = 2f)
    {
        if (!string.IsNullOrEmpty(message)) Debug.Log($"[Aviso] {message}");
    }

    /// <summary>Servidor → el cliente de ese jugador: no se le permitió una acción (suena el buzz en su equipo).</summary>
    public event System.Action<int> OnActionDenied;

    /// <summary>
    /// Acción no permitida: aviso en consola + sonido "error_buzz" para quien lo intentó ('who' null = el jugador local).
    /// Si la comprobación corre en el servidor por la acción de un cliente, el buzz suena en el equipo de ese cliente.
    /// </summary>
    public void DenyHint(string message, PlayerData who = null)
    {
        ShowLocalHint(message);
        PlayDeniedFor(who);
    }

    public void PlayDeniedFor(PlayerData who = null)
    {
        var me = LocalChatPlayer();
        if (who == null || who == me) { AudioManager.Play(SfxDenied, 0.8f, 0f, 0.25f); return; }
        if (!NetworkPrototypeHelper.IsRemoteClient) OnActionDenied?.Invoke(who.playerId);
    }

    public const string SfxDenied = "error_buzz";

    /// <summary>¿Hay un ataque en curso que impide terminar el turno? Muestra el aviso si es así.</summary>
    public bool WarnIfAttackBlocksEndTurn()
    {
        if (!isInCombat && !pvpInProgress)
        {
            var cur = GetCurrentPlayer();
            if (MandatoryAttackBlocks(cur)) { DenyHint(MandatoryAttackHint(cur) + " antes de pasar el turno", cur); return true; } // Ambush / Conquest
            if (!ForcedAttackBlocks(cur)) return false;
            DenyHint(ForcedAttackHint + " antes de pasar el turno", cur); // Monster Manual
            return true;
        }
        DenyHint(isInCombat ? "Estás atacando a un monstruo: termina el combate antes de pasar el turno" : "Estás atacando a un jugador: termina el ataque antes de pasar el turno", GetCurrentPlayer());
        return true;
    }
    public int PlayerEvasion(PlayerData p) => CurrentPvpEvasion;
    /// <summary>Evasión de los jugadores atacados según la versión de Battle Royale en juego (+3, +4 o +5).</summary>
    public int CurrentPvpEvasion => currentRoom != null && currentRoom.roomAttackedEvasion > 0 ? currentRoom.roomAttackedEvasion : BattleRoyaleHitRequirement;

    /// <summary>Acción de UI (doble clic o botón "Atacar" de la preview): ataca a 'target' o pide la siguiente tirada. En red remota lo valida el servidor.</summary>
    public void UiAttackPlayer(PlayerData target)
    {
        if (!NetworkPrototypeHelper.IsMyTurn() || !IsBattleRoyaleActive || target == null) return;
        var attacker = GetCurrentPlayer();
        if (attacker == null || attacker == target || target.health <= 0) return;
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.RequestAttackPlayerServerRpc(target.playerId);
        else AttackPlayer(attacker, target);
    }

    /// <summary>¿'attacker' puede atacar ahora a 'target'? (habitación Battle Royale, su turno, fase de acción, con ataques restantes).</summary>
    public bool CanAttackPlayer(PlayerData attacker, PlayerData target)
    {
        if (!IsBattleRoyaleActive || attacker == null || target == null || attacker == target) return false;
        if (target.health <= 0) return false;
        if (ForcedAttackBlocks(attacker)) return false; // Monster Manual: debe atacar a ese monstruo
        return CanPerformAction(attacker, "Attack") && GetRemainingFreeAttacks(attacker) > 0; // los ataques extra de Big Spider solo valen contra el mazo
    }

    private PlayerData _pvpTarget;
    private bool _pvpAwaitingRoll;
    private bool _pvpRollRequested;

    /// <summary>
    /// Servidor/offline: 'attacker' ataca a 'target' (consume un ataque). Igual que con un monstruo, el ataque sigue hasta que uno muera:
    /// cada tirada la pide el atacante (doble clic otra vez sobre el mismo jugador) y entre tiradas puede jugar Loot / usar objetos.
    /// Con un ataque ya en curso contra 'target', pide la siguiente tirada.
    /// </summary>
    public bool AttackPlayer(PlayerData attacker, PlayerData target)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || attacker == null || target == null) return false;
        if (pvpInProgress)
        {
            if (attacker != GetCurrentPlayer() || target != _pvpTarget || !_pvpAwaitingRoll) return false;
            _pvpRollRequested = true;
            return true;
        }
        if (!CanAttackPlayer(attacker, target)) return false;
        if (BlindRageBlocksOtherAttack(attacker)) return false; // Blind Rage: primero el mazo
        if (TryInnerEyeBeforeAttack(attacker)) return false;    // Blessing of the Inner Eye
        if (TaxBlocksAttack(attacker)) return false;            // Tax for the Mighty
        ConsumeAttack(attacker, false);
        _pvpCancelled = false;
        pvpInProgress = true;
        _pvpTarget = target;
        _pvpAwaitingRoll = false;
        _pvpRollRequested = true; // la primera tirada sale de inmediato (como el doble clic inicial contra un monstruo)
        _attackedThisTurn.Add(target.playerId);
        SetPvpMarker(target, true);
        PauseTurnTimer();
        StartCoroutine(PlayerAttackRoutine(attacker, target));
        return true;
    }

    private IEnumerator PlayerAttackRoutine(PlayerData attacker, PlayerData target)
    {
        while (attacker.health > 0 && target.health > 0 && GetCurrentPlayer() == attacker)
        {
            // Esperar a que el atacante pida la tirada (puede jugar Loot / usar objetos antes)
            _pvpAwaitingRoll = true;
            yield return new WaitUntil(() => _pvpRollRequested || attacker.health <= 0 || target.health <= 0 || GetCurrentPlayer() != attacker || _pvpCancelled);
            if (_pvpCancelled) break; // Lord of the Pit
            _pvpAwaitingRoll = false;
            if (!_pvpRollRequested) break;
            _pvpRollRequested = false;

            ClearRollAttackBonus();
            _pvpRolling = true;
            int? roll = null;
            _nextRollIsAttack = true;
            RollDice(6, v => roll = v, attacker);
            yield return new WaitUntil(() => roll.HasValue || _pvpCancelled);
            _pvpRolling = false;
            if (_pvpCancelled || !roll.HasValue) break; // Lord of the Pit: el ataque se canceló (su tirada también)

            bool hit = roll.Value >= CurrentPvpEvasion;
            int damage = attacker.attackDamage + combatRollAttackBonus + CursedEyeBonus(attacker, roll.Value);
            ClearRollAttackBonus();
            Debug.Log($"[GameManager][DIAG] Ataque a jugador: {attacker.playerName} -> {target.playerName}, tirada={roll.Value}, requiere={CurrentPvpEvasion}+, impacta={hit}, daño={damage}");

            if (attacker.health <= 0 || target.health <= 0) break; // la cadena de respuestas mató a alguien antes de aplicar la tirada
            if (_pvpCancelled) break; // Lord of the Pit

            if (hit)
            {
                if (damage > 0) { ChangePlayerHealth(target, -damage); yield return PvpSettle(); }
            }
            else
            {
                // Fallo: el atacado contraataca, igual que un monstruo (daño = su ataque)
                if (FireTrigger(TriggerEvent.OnAttackMiss, attacker)) // Tape Worm: 1 de daño a otro jugador (antes del contraataque)
                {
                    yield return PvpSettle();
                    if (attacker.health <= 0 || target.health <= 0 || _pvpCancelled) break;
                }
                yield return new WaitForSeconds(0.3f);
                if (target.attackDamage > 0 && !InfamyBlocks(attacker, roll.Value)) // Infamy: sin daño de combate con tiradas de ataque de 1
                {
                    int hpBefore = attacker.health;
                    ChangePlayerHealth(attacker, -target.attackDamage);
                    yield return PvpSettle();
                    if (roll.Value == 1 && attacker.health < hpBefore && attacker.health > 0) { FireHurtOnAttackRoll1(attacker, null, target); yield return PvpSettle(); } // Pink Eye
                }
            }
        }

        _pvpAwaitingRoll = false;
        _pvpRollRequested = false;
        _pvpRolling = false;
        _pvpTarget = null;
        _pvpCancelled = false;
        pvpInProgress = false;
        SetPvpMarker(target, false);
        ResumeTurnTimer();
        // Si el atacante murió, DeathOutsideCombatRoutine (lanzada por la muerte) paga sus penalizaciones y termina el turno.
    }

    /// <summary>Espera a que se asiente un daño: reemplazos (Guppy's Hairball), cadena, consultas (The Left Hand) y penalizaciones de muerte.</summary>
    private IEnumerator PvpSettle()
    {
        float waited = 0f;
        yield return null;
        while (waited < GameClock.NoLimit && ((_pendingDamageReplacements > 0 || _abaddonPending > 0) || Chain.IsRunning || IsCardDecisionOpen)) { waited += GameClock.DeltaTime; yield return null; }
        waited = 0f;
        yield return null;
        while (waited < GameClock.NoLimit && (_deathPenaltyInProgress || awaitingItemDiscardSelection || awaitingLootDiscardSelection)) { waited += GameClock.DeltaTime; yield return null; }
    }

    // ---- Marca de "vena de enfado" sobre la carta del jugador atacado (todas las pantallas) ----
    private GameObject _pvpMarker;

    /// <summary>Servidor/offline: muestra u oculta la marca en 'target' y la replica a los clientes.</summary>
    private void SetPvpMarker(PlayerData target, bool show)
    {
        if (target == null) return;
        ApplyPvpMarker(target, show);
        OnPvpMarkerChanged?.Invoke(target, show);
    }

    public event Action<PlayerData, bool> OnPvpMarkerChanged;

    /// <summary>Clientes: refleja la marca del jugador atacado.</summary>
    internal void Network_MirrorPvpMarker(PlayerData target, bool show) => ApplyPvpMarker(target, show);

    private void ApplyPvpMarker(PlayerData target, bool show)
    {
        if (_pvpMarker != null)
        {
            _pvpMarker.transform.DOKill();
            Destroy(_pvpMarker);
            _pvpMarker = null;
        }
        if (!show || target == null) return;
        if (UIRegistry.Instance == null || !UIRegistry.Instance.TryGetPlayerBoard(target.playerId, out var board) || board == null) return;
        var sr = board.characterCardRenderer;
        if (sr == null) return;
        _pvpMarker = BuildAngerMarker(sr, sr.transform.parent != null ? sr.transform.parent : sr.transform);
    }

    /// <summary>Servidor: la penalización de muerte de 'victim' (objeto destruido) pasa al jugador activo si fue atacado este turno (Battle Royale).</summary>
    private bool TryGiveDeathItemToAttacker(PlayerData victim, CardData item)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || victim == null || item == null) return false;
        if (!IsBattleRoyaleActive || !_attackedThisTurn.Contains(victim.playerId)) return false;
        var attacker = GetCurrentPlayer();
        if (attacker == null || attacker == victim) return false;
        if (item.isPassive) attacker.passiveItems.Add(item); else attacker.activeItems.Add(item);
        OnItemTransferred?.Invoke(victim, attacker, item);
        RefreshBoardItems(victim);
        RefreshBoardItems(attacker);
        OnItemsChanged?.Invoke(victim);
        OnItemsChanged?.Invoke(attacker);
        return true;
    }

    private void RefreshBoardItems(PlayerData p)
    {
        if (p != null && UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var board) && board != null) board.ForceRefreshItems();
    }

    /// <summary>Servidor: un objeto cambió de dueño (muerte en Battle Royale). Se replica a los clientes.</summary>
    public event Action<PlayerData, PlayerData, CardData> OnItemTransferred;

    /// <summary>Clientes: el objeto sale de 'from' y entra a 'to'.</summary>
    internal void Network_MirrorItemTransferred(PlayerData from, PlayerData to, CardData card)
    {
        if (from == null || to == null || card == null) return;
        var vis = PrepareItemTransferVisual(from, to, card);
        if (!RemoveFirstByCardId(from.activeItems, card.cardId)) RemoveFirstByCardId(from.passiveItems, card.cardId);
        if (card.isPassive) to.passiveItems.Add(card); else to.activeItems.Add(card);
        RefreshBoardItems(from);
        OnItemsChanged?.Invoke(from);
        OnItemsChanged?.Invoke(to);
        FinishItemTransferVisual(to, card, vis);
    }

    // ---- Vuelo de un objeto de un tablero a otro (donación): sale del tablero de 'from' y llega al de 'to', donde aparece al aterrizar ----
    private struct ItemTransferVisual { public bool valid; public Vector3 start, end; }

    private ItemTransferVisual PrepareItemTransferVisual(PlayerData from, PlayerData to, CardData item)
    {
        var v = new ItemTransferVisual();
        if (UIRegistry.Instance == null) return v;
        if (!UIRegistry.Instance.TryGetPlayerBoard(from.playerId, out var fb) || fb == null) return v;
        if (!UIRegistry.Instance.TryGetPlayerBoard(to.playerId, out var tb) || tb == null) return v;
        v.start = GetItemWorldPositionBeforeRemoval(fb, item);
        v.end = tb.GetItemWorldPositionAtIndex(-1);
        v.valid = true;
        tb.SuppressItemRefresh(true); // el objeto no aparece en el tablero destino hasta que aterriza
        return v;
    }

    private void FinishItemTransferVisual(PlayerData to, CardData item, ItemTransferVisual v)
    {
        if (!v.valid) { RefreshBoardItems(to); return; }
        StartCoroutine(ItemTransferFlightRoutine(to, item, v));
    }

    private IEnumerator ItemTransferFlightRoutine(PlayerData to, CardData item, ItemTransferVisual v)
    {
        var temp = new GameObject("ItemTransferAnim");
        var sr = temp.AddComponent<SpriteRenderer>();
        Sprite sp = item.frontSprite;
        if (sp == null && !string.IsNullOrEmpty(item.frontSpritePath)) sp = Resources.Load<Sprite>(item.frontSpritePath);
        sr.sprite = sp;
        sr.sortingLayerName = "Default";
        sr.sortingOrder = 1000;
        temp.transform.position = v.start;
        temp.transform.localScale = Vector3.one * 0.5f;
        var mid = (v.start + v.end) * 0.5f; mid.y += 1.5f;
        yield return temp.transform.DOPath(new[] { v.start, mid, v.end }, slideDuration, PathType.CatmullRom, PathMode.Full3D).SetEase(slideEase).WaitForCompletion();
        Destroy(temp);
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(to.playerId, out var tb) && tb != null)
        {
            tb.SuppressItemRefresh(false);
            tb.ForceRefreshItems();
        }
    }

    // ---------------------------------------------------------------- Reemplazo de daño (Guppy's Hairball)

    private int _pendingDamageReplacements; // daños retenidos esperando su tirada
    private int _noDamageReplacement;

    /// <summary>
    /// "Cada vez que fueras a recibir daño...": si el jugador tiene un objeto con ese disparador, el daño se RETIENE y el efecto
    /// del objeto entra en la cadena; al resolver, decide el daño final (ctx.applyGain). Devuelve true si retuvo el daño.
    /// </summary>
    private bool TryBeginDamageReplacement(PlayerData player, int damage)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || player == null || damage <= 0 || _noDamageReplacement > 0) return false;
        bool eligible = false;
        foreach (var item in player.passiveItems)
        {
            if (item == null || item.passiveTriggers == null) continue;
            foreach (var t in item.passiveTriggers)
                if (t != null && t.trigger == TriggerEvent.OnTakeDamage && t.replacesGain && !(t.oncePerTurn && item.triggerSpent)) eligible = true;
        }
        if (!eligible) return false;

        _pendingDamageReplacements++;
        int epoch = _replacementEpoch;
        bool applied = false;
        var ctx = new TriggerContext { amount = damage };
        ctx.applyGain = final =>
        {
            if (applied) return;
            applied = true;
            if (epoch != _replacementEpoch) return; // se abortó (The Fool / Broken Ankh 6): el daño retenido ya no se aplica
            _pendingDamageReplacements = Mathf.Max(0, _pendingDamageReplacements - 1);
            if (final <= 0) return;
            _noDamageReplacement++;
            try { ChangePlayerHealth(player, -final, preventable: false); }
            finally { _noDamageReplacement = Mathf.Max(0, _noDamageReplacement - 1); }
        };
        if (!FireTrigger(TriggerEvent.OnTakeDamage, player, ctx, onlyReplacing: true))
        {
            ctx.applyGain(damage); // no se pudo apilar: se aplica el daño original
            return true;
        }
        StartCoroutine(ApplyReplacedGainFallback(ctx, damage, 150f));
        return true;
    }

    // ---------------------------------------------------------------- Muerte de otro jugador (The Left Hand)

    private void FireOtherPlayerDeathTriggers(PlayerData dead)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null) return;
        foreach (var p in new List<PlayerData>(players))
        {
            if (p == null || p == dead || p.health <= 0) continue;
            FireTrigger(TriggerEvent.OnOtherPlayerDeath, p);
        }
        FireBloodMoney(dead);
        FireSpoilsOfWar(dead); // Spoils of War
    }

    /// <summary>
    /// "Recarga un objeto" (The Left Hand...): 'player' elige UN objeto activo gastado directamente en los tableros (o ninguno); los demás esperan.
    /// ownItemsOnly = "Recarga uno de los objetos que controles"; si no, valen los objetos de cualquier jugador.
    /// </summary>
    internal void BeginRechargeChoice(PlayerData player, bool ownItemsOnly = false, CardData except = null)
    {
        if (player == null || players == null) return;
        var options = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var owner in players)
        {
            if (owner == null || (ownItemsOnly && owner != player)) continue;
            if (owner.health <= 0 || IsRoundOneDead(owner)) continue; // jugador muerto (o que aún no jugó su primer turno): sus objetos no se recargan
            foreach (var item in owner.activeItems)
                if (item != null && item != except && !item.isPassive && !item.isReady && item.cardType != CardType.Soul && !item.rechargeOnlyBySelf) options.Add(new KeyValuePair<PlayerData, CardData>(owner, item)); // except: The Battery ("otro objeto")
        }
        if (options.Count == 0) return;
        BeginItemPick(player, options, index =>
        {
            if (index < 0 || index >= options.Count) return;
            var owner = options[index].Key; var item = options[index].Value;
            if (item.isReady || (!owner.activeItems.Contains(item))) return;
            item.isReady = true;
            OnItemRecharged?.Invoke(owner, item);
            RefreshBoardItems(owner);
            OnItemsChanged?.Invoke(owner);
        }, kind: 1);
    }

    // ---------------------------------------------------------------- Ataque pasivo (+N de ataque de objetos: Brimstone)

    private static int AttackBonusOf(CardData item, PlayerData owner = null)
    {
        if (item == null || item.silenced) return 0; // Dead Weight: silenciado, sin habilidades
        int n = 0;
        if (item.attackBonusIfEmptyHand > 0 && owner != null && LootInHand(owner).Count == 0) n += item.attackBonusIfEmptyHand; // Empty Vessel
        if (item.passiveModifiers != null)
            foreach (var m in item.passiveModifiers)
                if (m != null && m.modifierType == PassiveModifierType.StatModifier && m.statType == StatType.AttackDamage) n += m.modifierValue;
        if (item.attackBonusAtCounters > 0 && item.counters >= item.attackBonusAtCounters) n += 1; // Bum-Bo! nivel 10+
        if (item.attackPerCounters > 0) n += item.counters / item.attackPerCounters; // Abyss: +1 por cada 2 contadores
        return n;
    }

    /// <summary>
    /// Suma/resta a attackDamage el "+N ataque" de los objetos de cada jugador. Solo el servidor (u offline) lo calcula:
    /// attackDamage ya viaja a los clientes por OnPlayerAttackChanged.
    /// </summary>
    /// <summary>+N de ataque que dan ahora los objetos de 'p' (Ipecac, Brimstone...).</summary>
    internal static int PassiveAttackBonusOf(PlayerData p)
    {
        if (p == null) return 0;
        int bonus = 0;
        foreach (var it in p.passiveItems) bonus += AttackBonusOf(it, p);
        foreach (var it in p.activeItems) bonus += AttackBonusOf(it, p);
        bonus += RoomAttackBonusOf(p); // Samson's Blessing / Might for the Meek
        bonus += BalefulAttackBonus(p); // The Baleful: +1 con 1-2 almas, +2 con 3 o más
        return bonus;
    }

    /// <summary>Servidor: reenvía el ataque actual de cada jugador (corrige clientes que lo recalcularon sin el bono de la habitación).</summary>
    private void ResendPlayerAttacks()
    {
        if (players == null || NetworkPrototypeHelper.IsRemoteClient) return;
        ReconcilePassiveAttack();
        foreach (var p in players) if (p != null) OnPlayerAttackChanged?.Invoke(p, p.attackDamage);
    }

    private void ReconcilePassiveAttack()
    {
        if (players == null || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var p in players)
        {
            if (p == null) continue;
            int bonus = PassiveAttackBonusOf(p); // objetos + habitación
            int delta = bonus - p.attackBonusApplied;
            if (delta == 0) continue;
            p.attackBonusApplied = bonus;
            p.attackDamage += delta;
            OnPlayerAttackChanged?.Invoke(p, p.attackDamage);
        }
    }

    // ---------------------------------------------------------------- Brimstone / Donation Machine

    internal bool HasOtherLivingPlayer(PlayerData p)
    {
        if (players == null) return false;
        foreach (var o in players) if (o != null && o != p && o.health > 0) return true;
        return false;
    }

    /// <summary>Objetos no eternos (y que no sean almas) de 'owner' que puede dar, sin contar 'except' (la propia máquina).</summary>
    private List<CardData> GetDonatableItems(PlayerData owner, CardData except)
    {
        var list = new List<CardData>();
        if (owner == null) return list;
        foreach (var c in owner.activeItems) if (c != null && c != except && !c.isEternal && c.cardType != CardType.Soul) list.Add(c);
        foreach (var c in owner.passiveItems) if (c != null && c != except && !c.isEternal && c.cardType != CardType.Soul) list.Add(c);
        return list;
    }

    /// <summary>Mueve 'item' del tablero de 'from' al de 'to' (se replica a los clientes).</summary>
    private void TransferItem(PlayerData from, PlayerData to, CardData item)
    {
        if (from == null || to == null || item == null) return;
        var vis = PrepareItemTransferVisual(from, to, item);
        if (!from.activeItems.Remove(item)) { if (!from.passiveItems.Remove(item)) { if (vis.valid) RefreshBoardItems(to); return; } }
        if (item.isPassive) to.passiveItems.Add(item); else to.activeItems.Add(item);
        OnItemTransferred?.Invoke(from, to, item);
        OnItemStateChanged?.Invoke(to, item); // la copia de los clientes también recibe el estado (tapado/contadores)
        RefreshBoardItems(from);
        OnItemsChanged?.Invoke(from);
        OnItemsChanged?.Invoke(to);
        FinishItemTransferVisual(to, item, vis);
    }

    /// <summary>
    /// Donation Machine: 'giver' da un objeto no eterno (a elegir) a 'receiver' y gana 'coins'. El objeto se elige al resolver el efecto;
    /// si no elige ninguno (o ya no puede), no ocurre nada.
    /// </summary>
    internal void BeginDonation(PlayerData giver, CardData machine, PlayerData receiver, int coins)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || giver == null || receiver == null || receiver == giver || receiver.health <= 0) return;
        var options = GetDonatableItems(giver, machine);
        if (options.Count == 0) return;
        var itemOptions = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var o in options) itemOptions.Add(new KeyValuePair<PlayerData, CardData>(giver, o));
        BeginItemPick(giver, itemOptions, idx =>
        {
            if (idx < 0 || idx >= options.Count) return;
            var item = options[idx];
            if (!giver.activeItems.Contains(item) && !giver.passiveItems.Contains(item)) return;
            TransferItem(giver, receiver, item);
            ChangePlayerCoins(giver, coins);
        }, kind: 2);
    }

    /// <summary>Brimstone: causa 'amount' de daño a otro jugador (si hay varios, 'source' elige; sin elegir a tiempo, al azar).</summary>
    internal void DealDamageToOtherPlayerChoice(PlayerData source, int amount, bool includeSelf = false)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || source == null || players == null || amount <= 0) return;
        var cands = new List<PlayerData>();
        foreach (var o in players) if (o != null && (includeSelf || o != source) && o.health > 0) cands.Add(o);
        if (cands.Count == 0) return;
        if (cands.Count == 1) { ChangePlayerHealth(cands[0], -amount); return; }
        BeginPlayerPick(source, cands, idx =>
        {
            var t = cands[idx >= 0 && idx < cands.Count ? idx : UnityEngine.Random.Range(0, cands.Count)];
            if (t != null && t.health > 0) ChangePlayerHealth(t, -amount);
        });
    }
}
