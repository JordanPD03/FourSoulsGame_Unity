using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Guardar / cargar partida: CaptureSnapshot arma la foto completa del estado (solo en un momento quieto, ver IsIdleForSave)
/// y ApplySnapshot la vuelve a poner en la mesa en TODOS los procesos (host y clientes, en lugar de ContinueGameSetup).
/// Después, solo el servidor sigue el turno (StartPlayerTurn si el guardado es del inicio del turno, o ResumeSavedTurn).
/// </summary>
public partial class GameManager
{
    /// <summary>Identificador de esta partida (se conserva al cargarla); los guardados lo llevan en la cabecera.</summary>
    public string GameId { get; private set; } = Guid.NewGuid().ToString("N");
    /// <summary>true mientras se aplica una foto (no se autoguarda ni se repiten efectos de inicio).</summary>
    public bool ApplyingSnapshot { get; private set; }
    /// <summary>Servidor: se llama al empezar cada turno, ANTES de sus efectos (autoguardado silencioso).</summary>
    public event Action<int> OnTurnStartingForSave;

    // Estado de reglas de GameManager que se guarda (todo lo demás es transitorio: animaciones, ventanas abiertas, contadores "en curso").
    private static readonly string[] SavedGmFields =
    {
        "remainingAttacksByPlayer", "deckOnlyAttacks", "_turnSerial", "_roundOneDead", "_pendingTempAttackBuffs", "_coinGainFrom",
        "_edenItem", "_heldSpecialMonsters", "_pendingTempDiceBuffs", "_activeDiedThisTurn", "_lastResolvedRoll", "_damageHitsThisTurn",
        "_lambReceiver", "_attackedThisTurn", "_attacksDeclaredThisTurn", "_innerEyeDone", "_roomDutyRoom", "_gusHelpers",
        "_gusHelperAttackBonus", "_meekGranted", "_roomHpBuffed", "_roomHpInPlay", "_roomHpGone", "_pityUsed", "_heavyHeadPending",
        "_turnLootPlays", "_turnAbilities", "_turnCountsSerial", "_mirrorPlayer", "_mirrorBadgeTurn", "_mirrorCard", "_mirrorTurn",
        "_socialGoals", "_socialGoalsRewarded", "_crystalPredictions", "_rollSerial", "_itemCopies", "_hostHatShields",
        "_forcedAttackMonster", "_forcedAttackAlt", "_purchasesThisTurn", "_siblingCombat", "_characterVariant",
    };

    // ============================================================ ¿Se puede guardar ahora?

    /// <summary>Nada pendiente: sin cadena, combate, tirada, elección, revelado, vuelo de cartas ni selección. Solo en la fase de acción.</summary>
    public bool IsIdleForSave()
    {
        if (players == null || players.Count == 0 || IsGameOver || SetupIntroRunning || ApplyingSnapshot) return false;
        if (!isReadyForTurnAnnouncements || currentPhase != GamePhase.Action) return false;
        if (Chain.IsRunning || isInCombat || pvpInProgress || IsCardDecisionOpen || _rollsInFlight > 0 || IsDiceRolling || _deckRearrange != null) return false;
        if (isDrawing || TreasureRevealActive || _turnBannerShowing || awaitingDeckOverlayPlacement || _charEffectBusy > 0) return false;
        if (_pvpTarget != null || _roomPrompt != null || DetonatorVoteActive || SoulFlightActive || LootDealActive) return false;
        if (awaitingLootDiscardSelection || awaitingItemDiscardSelection || _deathPenaltyInProgress || _endOfTurnResolving || _endTurnDiscardRunning) return false;
        if (MonsterRefillPending || RollGlobalsPending || _cardFlightsInProgress > 0 || _treasureQueueRunning || _treasureGrantsPending > 0) return false;
        if (_bonusSoulAwarding || _dyingMonsters.Count > 0 || DeckPeekInProgress) return false;
        foreach (var kv in _lootInFlight) if (kv.Value > 0) return false;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return false;
        if (NetworkGameBridge.Instance != null && NetworkGameBridge.Instance.HasPendingSelection) return false;
        return true;
    }

    // ============================================================ Capturar

    /// <summary>Foto del estado actual. machineIds: el ID de PC de cada asiento (puede ser null).</summary>
    public GameSnapshot CaptureSnapshot(bool startOfTurn, int turnPlayer, string[] machineIds)
    {
        var snap = new GameSnapshot
        {
            gameId = GameId,
            turnNumber = _turnSerial,
            startOfTurn = startOfTurn,
            turnPlayer = turnPlayer,
            phase = (int)currentPhase,
            turnTimeRemaining = turnTimeRemaining,
        };
        var uids = new Dictionary<CardData, int>(ReferenceEqualityComparer<CardData>.Instance);
        var pending = new List<CardData>();
        int Uid(CardData c)
        {
            if (c == null) return -1;
            if (uids.TryGetValue(c, out var u)) return u;
            u = uids.Count;
            uids[c] = u;
            pending.Add(c);
            return u;
        }
        int[] Uids(IEnumerable<CardData> list) => list == null ? new int[0] : list.Select(Uid).ToArray();
        int Idx(PlayerData p) => p == null ? -1 : players.IndexOf(p);

        // Jugadores
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (p == null) { snap.players.Add(new PlayerState()); continue; }
            if (p.extraSoulsOnCard == null) p.extraSoulsOnCard = new Dictionary<int, int>(); // jugadores serializados por la escena: Unity no guarda diccionarios
            var ps = new PlayerState
            {
                machineId = machineIds != null && i < machineIds.Length ? machineIds[i] : null,
                name = p.playerName,
                character = (int)p.character,
                souls = p.souls,
                hand = Uids(p.hand), active = Uids(p.activeItems), passive = Uids(p.passiveItems), soulCards = Uids(p.soulCards),
                extraSoulKeys = p.extraSoulsOnCard.Keys.ToArray(), extraSoulVals = p.extraSoulsOnCard.Values.ToArray(),
            };
            var names = new List<string>(); var vals = new List<string>();
            foreach (var fi in ValueFields(typeof(PlayerData)))
            {
                if (fi.Name == "playerId") continue;
                names.Add(fi.Name); vals.Add(EncodeScalar(fi.GetValue(p)));
            }
            ps.f = names.ToArray(); ps.v = vals.ToArray();
            snap.players.Add(ps);
        }

        // Mazos y descartes
        snap.lootDeck = Uids(lootDeck); snap.treasureDeck = Uids(treasureDeck); snap.monsterDeck = Uids(monsterDeck); snap.roomDeck = Uids(roomDeck);
        snap.lootDiscard = Uids(lootDiscard); snap.treasureDiscard = Uids(treasureDiscard); snap.monsterDiscard = Uids(monsterDiscard); snap.roomDiscard = Uids(roomDiscard);
        snap.shop = Uids(shopRevealed);

        // Espacios de monstruos (sin el de Gus: se arma con la habitación)
        var mgr = MonsterSlotManager.Instance;
        if (mgr != null)
        {
            snap.activeMonsterSlots = mgr.ActiveSlotCount;
            foreach (var s in mgr.GetAllSlots())
            {
                if (s == null || s.IsSpecialSlot) continue;
                snap.slots.Add(new SlotState { baseCard = Uid(s.GetBaseMonster()), over = Uids(s.GetOverlayMonsters()) });
            }
        }

        snap.currentRoom = Uid(currentRoom);
        snap.roomHealth = currentRoom != null ? currentRoom.health : 0;
        snap.bonusSouls = Uids(_bonusSouls);
        snap.bonusSoulWinners = _bonusSoulWinner.ToArray();

        // Estado de reglas
        var ctx = new Codec { uid = Uid, idx = Idx };
        foreach (var name in SavedGmFields)
        {
            var fi = typeof(GameManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) { Debug.LogWarning($"[Save] Campo '{name}' no encontrado en GameManager"); continue; }
            snap.gm.Add(new FieldState { n = name, v = ctx.Encode(fi.GetValue(this), fi.FieldType, 0) });
        }

        // Cartas (las que aparecieron al recorrer todo, incluidas las referenciadas solo desde el estado de reglas)
        for (int i = 0; i < pending.Count; i++)
        {
            var c = pending[i];
            var cs = new CardState { id = c.cardId };
            var fresh = FreshCardFor(c);
            bool isCopy = c.copyOriginal != null;
            if (isCopy)
            {
                cs.copySrc = Uid(c.copySource);
                cs.copyMode = c.copyPermanent ? 2 : c.IsGlitchCopy ? 3 : 1;
                cs.copyOneShot = c.copyOneShot;
            }
            var names = new List<string>(); var vals = new List<string>();
            foreach (var fi in ValueFields(typeof(CardData)))
            {
                if (fi.Name == "cardId") continue;
                var cur = TryGetSilencedOriginal(c, fi, out var orig) ? orig : fi.GetValue(c); // Dead Weight: se guarda el valor real
                if (!isCopy && fresh != null && Equals(cur, fi.GetValue(fresh))) continue; // igual que el asset: no hace falta
                names.Add(fi.Name); vals.Add(EncodeScalar(cur));
            }
            cs.f = names.ToArray(); cs.v = vals.ToArray();
            snap.cards.Add(cs);
        }
        return snap;
    }

    private static CardData FreshCardFor(CardData c)
    {
        var so = c.copyOriginal != null ? c.copyOriginal.sourceScriptableObject : c.sourceScriptableObject;
        return so != null ? so.ToCardData() : null;
    }

    /// <summary>JSON comparable (sin fecha ni tipo de guardado): sirve para saber si hay progreso sin guardar.</summary>
    public static string ComparableBody(GameSnapshot snap)
    {
        if (snap == null) return null;
        string at = snap.savedAt; bool auto = snap.autosave;
        snap.savedAt = ""; snap.autosave = false;
        string body = SaveFiles.ToJson(snap);
        snap.savedAt = at; snap.autosave = auto;
        return body;
    }

    // ============================================================ Aplicar

    /// <summary>
    /// Pone la partida guardada en la mesa (todos los procesos). No arranca el turno: eso lo hace el servidor con
    /// BeginTurnFromSnapshot después de que todos aplicaron la foto.
    /// </summary>
    public void ApplySnapshot(GameSnapshot snap, Dictionary<int, CardDataSO> registry, int localPlayerIndex)
    {
        if (snap == null) return;
        MonsterSlot.MuteRevealUntil = Time.unscaledTime + 3f; // los monstruos que se ponen en la mesa no rugen
        ApplyingSnapshot = true;
        try { ApplySnapshotInner(snap, registry, localPlayerIndex); }
        catch (Exception e) { Debug.LogError($"[Save] Error al aplicar la partida guardada: {e}"); }
        finally { ApplyingSnapshot = false; }
    }

    private void ApplySnapshotInner(GameSnapshot snap, Dictionary<int, CardDataSO> registry, int localPlayerIndex)
    {
        if (!string.IsNullOrEmpty(snap.gameId)) GameId = snap.gameId;
        EnsurePlayersInitialized();
        TrimPlayersTo(snap.players.Count);

        // 1) Cartas
        var cards = new CardData[snap.cards.Count];
        for (int i = 0; i < snap.cards.Count; i++)
        {
            var cs = snap.cards[i];
            if (registry != null && registry.TryGetValue(cs.id, out var so) && so != null) cards[i] = so.ToCardData();
            else { Debug.LogWarning($"[Save] Carta {cs.id} no encontrada en el registro"); cards[i] = null; }
        }
        CardData C(int uid) => uid >= 0 && uid < cards.Length ? cards[uid] : null;
        List<CardData> L(int[] ids) => ids == null ? new List<CardData>() : ids.Select(C).Where(c => c != null).ToList();
        var cardFields = ValueFields(typeof(CardData)).ToDictionary(f => f.Name);
        for (int i = 0; i < snap.cards.Count; i++)
        {
            var cs = snap.cards[i]; var c = cards[i];
            if (c == null) continue;
            if (cs.copySrc >= 0 && C(cs.copySrc) != null)
            {
                if (cs.copyMode == 2) c.BecomeFullCopyOf(C(cs.copySrc));
                else if (cs.copyMode == 3) { c.BecomeFullCopyOf(C(cs.copySrc)); c.copyPermanent = false; } // Glitch
                else c.BecomeCopyOf(C(cs.copySrc));
                c.copyOneShot = cs.copyOneShot;
            }
            ApplyFields(c, cs.f, cs.v, cardFields);
        }

        // 2) Jugadores
        var playerFields = ValueFields(typeof(PlayerData)).ToDictionary(f => f.Name);
        for (int i = 0; i < players.Count && i < snap.players.Count; i++)
        {
            var p = players[i]; var ps = snap.players[i];
            ApplyFields(p, ps.f, ps.v, playerFields);
            p.playerId = i;
            p.hasChosenCharacter = true;
            p.hand = L(ps.hand); p.activeItems = L(ps.active); p.passiveItems = L(ps.passive); p.soulCards = L(ps.soulCards);
            if (p.extraSoulsOnCard == null) p.extraSoulsOnCard = new Dictionary<int, int>();
            p.extraSoulsOnCard.Clear();
            if (ps.extraSoulKeys != null) for (int k = 0; k < ps.extraSoulKeys.Length && k < ps.extraSoulVals.Length; k++) p.extraSoulsOnCard[ps.extraSoulKeys[k]] = ps.extraSoulVals[k];
        }

        // 3) Mazos, descartes, tienda
        lootDeck = L(snap.lootDeck); treasureDeck = L(snap.treasureDeck); monsterDeck = L(snap.monsterDeck); roomDeck = L(snap.roomDeck);
        lootDiscard = L(snap.lootDiscard); treasureDiscard = L(snap.treasureDiscard); monsterDiscard = L(snap.monsterDiscard); roomDiscard = L(snap.roomDiscard);
        networkDecksApplied = true; _decksPrepared = true;
        shopRevealed = snap.shop != null ? snap.shop.Select(C).ToList() : new List<CardData>();
        _shopFromServer = true;

        // 4) Almas globales (sin la presentación)
        _bonusSouls.Clear(); _bonusSoulWinner.Clear();
        if (snap.bonusSouls != null)
            for (int i = 0; i < snap.bonusSouls.Length; i++)
            {
                var b = C(snap.bonusSouls[i]); if (b == null) continue;
                _bonusSouls.Add(b);
                _bonusSoulWinner.Add(snap.bonusSoulWinners != null && i < snap.bonusSoulWinners.Length ? snap.bonusSoulWinners[i] : -1);
            }
        BonusSoulsButtonReady = true;
        // El botón de las almas (en el menú hamburguesa, y el atajo Tab) se creaba solo en la presentación inicial, que al cargar se salta
        BonusSoulsUI.Ensure();
        OnBonusSoulsChanged?.Invoke();

        // 5) Estado de reglas
        var ctx = new Codec { card = C, player = pi => pi >= 0 && pi < players.Count ? players[pi] : null };
        foreach (var fs in snap.gm)
        {
            var fi = typeof(GameManager).GetField(fs.n, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) continue;
            try { ctx.DecodeInto(this, fi, fs.v); }
            catch (Exception e) { Debug.LogWarning($"[Save] No se pudo restaurar '{fs.n}': {e.Message}"); }
        }
        ApplyCharacterVariant(); // Eden: el mismo frente que tenía al guardar

        // 6) Turno (sin efectos: los pone el servidor después)
        currentPlayerIndex = Mathf.Clamp(snap.turnPlayer, 0, players.Count - 1);
        ShopCursesArmed = true;
        isReadyForTurnAnnouncements = true;
        _declaredWinnerId = -1;
        turnTimeRemaining = snap.turnTimeRemaining;
        turnTimerActive = false;
        simulateLocalHandFollowsCurrentTurn = false;

        // 7) Mesa visible
        BoardCover.Reveal();
        var boardUI = FindFirstObjectByType<BoardUIManager>();
        if (boardUI != null) { if (localPlayerIndex >= 0) boardUI.localPlayerIndex = localPlayerIndex; boardUI.TrySetup(); }
        OnShopUpdated?.Invoke(new List<CardData>(shopRevealed));
        OnBonusSoulsChanged?.Invoke();

        var room = C(snap.currentRoom);
        currentRoom = room;
        OnRoomChanged?.Invoke(null, room, true); // RoomUI + espacio de Gus (entra con la vida completa)
        if (room != null) room.health = snap.roomHealth;

        var mgr = MonsterSlotManager.Instance;
        if (mgr != null)
        {
            mgr.SetActiveSlotCount(snap.activeMonsterSlots);
            var slots = mgr.GetAllSlots().Where(s => s != null && !s.IsSpecialSlot).ToList();
            while (slots.Count < snap.slots.Count && mgr.AddMonsterSlot(false)) slots = mgr.GetAllSlots().Where(s => s != null && !s.IsSpecialSlot).ToList();
            for (int i = 0; i < slots.Count; i++)
            {
                var sl = slots[i];
                sl.ClearMonster();
                if (i >= snap.slots.Count) continue;
                var st = snap.slots[i];
                var b = C(st.baseCard);
                if (b != null) mgr.SetMonsterDirect(sl, b);
                if (st.over != null) foreach (var o in L(st.over)) { var obj = mgr.CreateMonsterCardObject(o); if (obj != null) sl.SetMonsterOverlay(o, obj); }
            }
            foreach (var sl in mgr.GetAllSlots())
            {
                if (sl == null || !sl.HasMonster()) continue;
                sl.UpdateHealthDisplay(); sl.UpdateDiceDisplay(); sl.UpdateAttackDisplay();
                var m = sl.GetMonsterData();
                sl.SetDamageShieldVisual(m != null && m.damageShield);
            }
        }

        foreach (var type in new[] { CardType.Loot, CardType.Treasure, CardType.Monster, CardType.Room })
            if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetDiscardPile(type, out var pile) && pile != null) pile.RefreshTop();

        foreach (var p in players)
        {
            if (p == null) continue;
            OnHandCountChanged?.Invoke(p);
            OnItemsChanged?.Invoke(p);
            OnPlayerLootStateChanged?.Invoke(p);
        }
        var me = localPlayerIndex >= 0 ? GetPlayer(localPlayerIndex) : null;
        if (me != null) RebuildHandUIForPlayer(me);
        OnSocialGoalsChanged?.Invoke(PackSocialGoals());
        OnPurchasesChanged?.Invoke(_purchasesThisTurn);
        SeedLogTrackers(); // el registro no debe contar la carga como daño/monedas ganadas
        OnTurnTimerUpdated?.Invoke(turnTimeRemaining, turnDurationSeconds);
        Debug.Log($"[Save] Partida aplicada: {players.Count} jugadores, turno de {GetPlayer(currentPlayerIndex)?.playerName}, inicio de turno={snap.startOfTurn}");
    }

    /// <summary>Servidor: tras aplicar la foto en todos, sigue la partida (con los mirrors ya suscritos).</summary>
    public void BeginTurnFromSnapshot(GameSnapshot snap)
    {
        if (snap == null || NetworkPrototypeHelper.IsRemoteClient) return;
        StartBonusSoulWatch();
        if (snap.startOfTurn) { StartPlayerTurn(currentPlayerIndex); return; }
        ResumeSavedTurn(currentPlayerIndex, snap.turnTimeRemaining);
    }

    /// <summary>Guardado a mitad de turno: se muestra "Turno de X" y se vuelve a la fase de acción sin repetir los efectos de inicio.</summary>
    private void ResumeSavedTurn(int playerIndex, float timeRemaining)
    {
        currentPlayerIndex = playerIndex;
        _endTurnTriggersFired = false; _endOfTurnResolving = false; _endTurnHandChecked = false; _mustAttackPenaltyChecked = false;
        ChangePhase(GamePhase.Start);
        if (EffectStackManagerInstance != null) EffectStackManagerInstance.BeginTurnPriority();
        int purchases = _purchasesThisTurn; bool pity = _pityUsed;
        OnPlayerTurnChanged?.Invoke(playerIndex);
        _purchasesThisTurn = purchases; _pityUsed = pity;
        OnPurchasesChanged?.Invoke(_purchasesThisTurn); // los clientes ponen sus compras en 0 al cambiar de turno: se corrige
        if (players != null) foreach (var p in players) if (p != null) { RefreshExtraAttackBadge(p); OnFamineCountsChanged?.Invoke(p.playerId, TurnCount(_turnLootPlays, p), TurnCount(_turnAbilities, p)); }
        if (_mirrorPlayer != null) OnMirrorBuffChanged?.Invoke(_mirrorPlayer.playerId, true);

        if (useTurnTimer)
        {
            turnTimeRemaining = Mathf.Clamp(timeRemaining, 0f, turnDurationSeconds);
            turnTimerActive = true;
            _turnTimeExpired = false; _expiredIdleSince = -1f;
            OnTurnTimerUpdated?.Invoke(turnTimeRemaining, turnDurationSeconds);
        }
        if (turnAnnouncerUI != null)
        {
            Action done = null;
            done = () => { turnAnnouncerUI.OnAnimationComplete -= done; ChangePhase(GamePhase.Action); };
            turnAnnouncerUI.OnAnimationComplete += done;
        }
        else ChangePhase(GamePhase.Action);
    }

    /// <summary>Llamado al principio de StartPlayerTurn (servidor): autoguardado silencioso del inicio del turno.</summary>
    private void NotifyTurnStartingForSave(int playerIndex)
    {
        if (ApplyingSnapshot || NetworkPrototypeHelper.IsRemoteClient || IsGameOver) return;
        try { OnTurnStartingForSave?.Invoke(playerIndex); }
        catch (Exception e) { Debug.LogWarning($"[Save] Autoguardado falló: {e.Message}"); }
    }

    // ============================================================ Reflexión / codificación

    private static readonly Dictionary<Type, FieldInfo[]> s_valueFields = new Dictionary<Type, FieldInfo[]>();

    /// <summary>Campos de instancia de valor simple (int, bool, float, enum, string) de un tipo.</summary>
    private static FieldInfo[] ValueFields(Type t)
    {
        if (s_valueFields.TryGetValue(t, out var arr)) return arr;
        arr = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => !f.IsInitOnly && !f.Name.Contains("k__BackingField") && IsScalar(f.FieldType))
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        s_valueFields[t] = arr;
        return arr;
    }

    private static bool IsScalar(Type t) => t == typeof(int) || t == typeof(bool) || t == typeof(float) || t == typeof(string) || t.IsEnum;

    private static string EncodeScalar(object v)
    {
        if (v == null) return "\u0000null";
        if (v is Enum) return Convert.ToInt32(v).ToString(CultureInfo.InvariantCulture);
        if (v is float f) return f.ToString("R", CultureInfo.InvariantCulture);
        if (v is bool b) return b ? "1" : "0";
        return Convert.ToString(v, CultureInfo.InvariantCulture);
    }

    private static object DecodeScalar(string s, Type t)
    {
        if (s == "\u0000null") return null;
        if (t == typeof(string)) return s;
        if (t == typeof(bool)) return s == "1" || s == "True" || s == "true";
        if (t == typeof(int)) return int.Parse(s, CultureInfo.InvariantCulture);
        if (t == typeof(float)) return float.Parse(s, CultureInfo.InvariantCulture);
        if (t.IsEnum) return Enum.ToObject(t, int.Parse(s, CultureInfo.InvariantCulture));
        return null;
    }

    private static void ApplyFields(object target, string[] names, string[] vals, Dictionary<string, FieldInfo> fields)
    {
        if (names == null || vals == null) return;
        for (int i = 0; i < names.Length && i < vals.Length; i++)
        {
            if (!fields.TryGetValue(names[i], out var fi)) continue;
            try { fi.SetValue(target, DecodeScalar(vals[i], fi.FieldType)); }
            catch (Exception e) { Debug.LogWarning($"[Save] Campo {names[i]}: {e.Message}"); }
        }
    }

    /// <summary>Comparador por referencia (CardData puede repetirse con los mismos valores; cada instancia es una carta distinta).</summary>
    private sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T> where T : class
    {
        public static readonly ReferenceEqualityComparer<T> Instance = new ReferenceEqualityComparer<T>();
        public bool Equals(T a, T b) => ReferenceEquals(a, b);
        public int GetHashCode(T o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
    }

    /// <summary>
    /// Codifica valores de campos de GameManager como texto: escalares, cartas (uid), jugadores (índice), listas, conjuntos,
    /// diccionarios, pares y clases simples (p.ej. bufos temporales). Cada nivel de anidación usa su propio separador.
    /// </summary>
    private class Codec
    {
        public Func<CardData, int> uid;
        public Func<PlayerData, int> idx;
        public Func<int, CardData> card;
        public Func<int, PlayerData> player;

        private static readonly char[] Sep = { '\u00A6', '\u00A7', '\u00A4', '\u00AC', '\u00B5', '\u00B6', '\u00B8', '\u00BA' };
        private const string Null = "~";

        private static char S(int d) => Sep[Mathf.Clamp(d, 0, Sep.Length - 1)];

        public string Encode(object v, Type t, int d)
        {
            if (v == null) return Null;
            if (IsScalar(t)) return EncodeScalar(v);
            if (t == typeof(CardData)) return uid((CardData)v).ToString(CultureInfo.InvariantCulture);
            if (t == typeof(PlayerData)) return idx((PlayerData)v).ToString(CultureInfo.InvariantCulture);
            if (t.IsArray)
            {
                var et = t.GetElementType();
                var parts = new List<string>();
                foreach (var e in (Array)v) parts.Add(Encode(e, et, d + 1));
                return string.Join(S(d).ToString(), parts);
            }
            if (t.IsGenericType)
            {
                var g = t.GetGenericTypeDefinition();
                var args = t.GetGenericArguments();
                if (g == typeof(KeyValuePair<,>))
                {
                    var k = t.GetProperty("Key").GetValue(v); var val = t.GetProperty("Value").GetValue(v);
                    return Encode(k, args[0], d + 1) + S(d) + Encode(val, args[1], d + 1);
                }
                if (g == typeof(Dictionary<,>))
                {
                    var parts = new List<string>();
                    foreach (DictionaryEntry e in (IDictionary)v) parts.Add(Encode(e.Key, args[0], d + 2) + S(d + 1) + Encode(e.Value, args[1], d + 2));
                    return string.Join(S(d).ToString(), parts);
                }
                if (g == typeof(List<>) || g == typeof(HashSet<>))
                {
                    var parts = new List<string>();
                    foreach (var e in (IEnumerable)v) parts.Add(Encode(e, args[0], d + 1));
                    return string.Join(S(d).ToString(), parts);
                }
            }
            if (t.IsClass)
            {
                var fs = ObjFields(t);
                return string.Join(S(d).ToString(), fs.Select(f => Encode(f.GetValue(v), f.FieldType, d + 1)));
            }
            return Null;
        }

        public object Decode(string s, Type t, int d)
        {
            if (s == Null) return null;
            if (IsScalar(t)) return DecodeScalar(s, t);
            if (t == typeof(CardData)) return card(int.Parse(s, CultureInfo.InvariantCulture));
            if (t == typeof(PlayerData)) return player(int.Parse(s, CultureInfo.InvariantCulture));
            if (t.IsArray)
            {
                var et = t.GetElementType();
                var parts = Split(s, d);
                var arr = Array.CreateInstance(et, parts.Length);
                for (int i = 0; i < parts.Length; i++) arr.SetValue(Decode(parts[i], et, d + 1), i);
                return arr;
            }
            if (t.IsGenericType)
            {
                var g = t.GetGenericTypeDefinition();
                var args = t.GetGenericArguments();
                if (g == typeof(KeyValuePair<,>))
                {
                    var parts = s.Split(S(d));
                    return Activator.CreateInstance(t, Decode(parts[0], args[0], d + 1), Decode(parts.Length > 1 ? parts[1] : Null, args[1], d + 1));
                }
                var inst = Activator.CreateInstance(t);
                FillCollection(inst, s, t, d);
                return inst;
            }
            if (t.IsClass)
            {
                var obj = Activator.CreateInstance(t, true);
                var fs = ObjFields(t);
                var parts = s.Split(S(d));
                for (int i = 0; i < fs.Length && i < parts.Length; i++) fs[i].SetValue(obj, Decode(parts[i], fs[i].FieldType, d + 1));
                return obj;
            }
            return null;
        }

        /// <summary>Restaura un campo: las colecciones se vacían y se llenan (sirve con campos readonly), el resto se asigna.</summary>
        public void DecodeInto(object owner, FieldInfo fi, string s)
        {
            var t = fi.FieldType;
            var cur = fi.GetValue(owner);
            if (cur != null && t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(List<>) || t.GetGenericTypeDefinition() == typeof(HashSet<>) || t.GetGenericTypeDefinition() == typeof(Dictionary<,>)))
            {
                FillCollection(cur, s == Null ? "" : s, t, 0);
                return;
            }
            if (cur is Array curArr && t.IsArray)
            {
                var arr = (Array)Decode(s, t, 0);
                if (arr != null && arr.Length == curArr.Length) { Array.Copy(arr, curArr, arr.Length); return; }
                if (!fi.IsInitOnly) fi.SetValue(owner, arr);
                return;
            }
            fi.SetValue(owner, Decode(s, t, 0));
        }

        private void FillCollection(object inst, string s, Type t, int d)
        {
            var g = t.GetGenericTypeDefinition();
            var args = t.GetGenericArguments();
            if (g == typeof(Dictionary<,>))
            {
                var dict = (IDictionary)inst;
                dict.Clear();
                foreach (var part in Split(s, d))
                {
                    var kv = part.Split(S(d + 1));
                    var k = Decode(kv[0], args[0], d + 2);
                    if (k == null) continue;
                    dict[k] = Decode(kv.Length > 1 ? kv[1] : Null, args[1], d + 2);
                }
                return;
            }
            t.GetMethod("Clear").Invoke(inst, null);
            var add = t.GetMethod("Add");
            foreach (var part in Split(s, d))
            {
                var e = Decode(part, args[0], d + 1);
                if (e == null && !args[0].IsValueType) continue; // carta/jugador que ya no existe
                add.Invoke(inst, new[] { e });
            }
        }

        private static string[] Split(string s, int d) => string.IsNullOrEmpty(s) ? new string[0] : s.Split(S(d));

        private static FieldInfo[] ObjFields(Type t) =>
            t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
    }
}
