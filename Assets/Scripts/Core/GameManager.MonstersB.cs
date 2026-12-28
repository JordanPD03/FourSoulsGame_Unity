using System.Collections.Generic;
using UnityEngine;

/// <summary>Monstruos del lote B: ataques obligatorios (Ambush, Conquest).</summary>
public partial class GameManager
{
    /// <summary>¿'p' (jugador activo, vivo) aún debe atacar (Ambush / Conquest) y le quedan ataques para hacerlo?</summary>
    internal bool MandatoryAttackBlocks(PlayerData p)
    {
        if (p == null || p.health <= 0 || p != GetCurrentPlayer()) return false;
        if (p.mustAttackAny + p.mustAttackDeck <= 0) return false;
        if (TaxUnaffordable(p)) return false; // Tax for the Mighty: no puede pagar para atacar
        return GetRemainingAttacks(p) > 0; // "si es posible"
    }

    /// <summary>Texto del debuff: cuántas veces y a qué debe atacar.</summary>
    public static string MandatoryAttackHint(PlayerData p)
    {
        if (p == null) return "";
        string deck = p.mustAttackDeck > 0 ? $"atacar al mazo de monstruos {Times(p.mustAttackDeck)}" : null;
        string any = p.mustAttackAny > 0 ? $"atacar {Times(p.mustAttackAny)} más" : null;
        if (deck != null && any != null) return $"Debes {deck} y {any} este turno";
        return $"Debes {deck ?? any} este turno";
    }

    private static string Times(int n) => n == 1 ? "1 vez" : $"{n} veces";

    internal void ClearMandatoryAttacks()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null) return;
        foreach (var p in players)
            if (p != null && (p.mustAttackAny != 0 || p.mustAttackDeck != 0)) { p.mustAttackAny = 0; p.mustAttackDeck = 0; OnPlayerLootStateChanged?.Invoke(p); }
    }

    // ---------------------------------------------------------------- Lote C: maldiciones y monstruos malditos

    internal const int KindGuppyPick = 55; // Cursed Chest / Devil Deal: objeto de Guppy del mazo de Tesoros a ganar (panel)

    internal void GrantGuppyItemPublic(PlayerData p) { if (p != null && !NetworkPrototypeHelper.IsRemoteClient) GrantGuppyItem(p); }
    internal void BeginDestroyOwnSoulPublic(PlayerData p) { if (p != null && !NetworkPrototypeHelper.IsRemoteClient) BeginDestroyOwnSoul(p); }

    /// <summary>Descarta 'count' cartas de Loot elegidas en el abanico, una a una (Curse of Amnesia: 2; Cursed Fatty: 1). Retiene la cadena.</summary>
    internal void BeginDiscardLootCount(PlayerData player, int count)
    {
        if (player == null || NetworkPrototypeHelper.IsRemoteClient || count <= 0 || LootInHand(player).Count == 0) return;
        StartCoroutine(Busy(DiscardLootCountRoutine(player, count)));
    }

    /// <summary>Igual que el descarte por exceso de mano: se marcan TODAS las cartas a la vez y luego se descartan juntas.</summary>
    private System.Collections.IEnumerator DiscardLootCountRoutine(PlayerData player, int count)
    {
        int n = UnityEngine.Mathf.Min(count, LootInHand(player).Count);
        if (n <= 0) yield break;
        var chosenList = new System.Collections.Generic.List<CardData>();
        BeginLootDiscardSelection(player, sel => { if (sel != null && !chosenList.Contains(sel)) chosenList.Add(sel); }, n);
        float elapsed = 0f, timeout = GameClock.NoLimit;
        while (awaitingLootDiscardSelection && elapsed < timeout) { elapsed += GameClock.DeltaTime; yield return null; }
        if (awaitingLootDiscardSelection) OnLootDiscardSelectionTimedOut?.Invoke(player);
        awaitingLootDiscardSelection = false;
        lootSelectionPlayer = null;
        onLootDiscardSelected = null;
        pendingLootSelectionCandidate = null;
        _lootDiscardNeeded = 1;
        _lootDiscardPicked.Clear();
        SetSelectionOverlay(false);
        if (turnAnnouncerUI != null) turnAnnouncerUI.HideMessage();

        // Obligatorio: las que faltaron (tiempo agotado) se completan al azar
        chosenList.RemoveAll(c => c == null || !player.hand.Contains(c));
        var pool = LootInHand(player).FindAll(c => !chosenList.Contains(c));
        while (chosenList.Count < n && pool.Count > 0) { int r = UnityEngine.Random.Range(0, pool.Count); chosenList.Add(pool[r]); pool.RemoveAt(r); }

        foreach (var c in chosenList)
        {
            UnityEngine.Vector3? startPos = TryGetPlayerHandWorldPosition(player);
            int handIndex = player.hand.IndexOf(c);
            DiscardCard(player, c);
            OnDeathPenaltyLootDiscarded?.Invoke(player, c, handIndex);
            if (!IsLocalPlayer(player))
            {
                if (startPos.HasValue) AnimateItemToDiscard(c, player, startPos.Value, 0.2f);
                else ResumeDiscardVisuals(c.cardType, refreshNow: true);
            }
            yield return new UnityEngine.WaitForSeconds(0.15f);
        }
        yield return new UnityEngine.WaitForSeconds(slideDuration + 0.3f);
        float wait = 0f;
        while (ShouldSuppressDiscardVisuals(CardType.Loot) && wait < 3f) { wait += GameClock.DeltaTime; yield return null; }
    }

    // ---------------------------------------------------------------- Lote C: Delirium, Dark One, Death, Dank Globin

    internal const int KindDeathKill = 56;    // Death: el jugador activo mata a un jugador
    internal const int KindDankGlobin = 57;   // Dank Globin: el jugador activo elige quién descarta 2 de Loot

    /// <summary>Bonus al dado de 'm': el global (Baby Haunt, Curse of the Blind) + Delirium por cada OTRO monstruo visible que lo dé.</summary>
    public int MonsterDiceBonusFor(CardData m)
    {
        int n = MonsterDiceBonus();
        foreach (var o in VisibleMonsters())
            if (o != null && o != m && o.othersDiceBonus > 0) n += o.othersDiceBonus;
        if (m != null && m.lowHealthDiceBonus != 0 && m.health <= m.lowHealthDiceAt) n += m.lowHealthDiceBonus; // Gurglings: -1 // Larry Jr. / Mask of Infamy
        var atk = GetCurrentPlayer(); // Pills!: "los monstruos que ataques" (el jugador activo es quien ataca)
        if (atk != null) n += atk.attackedMonsterDiceMod;
        return n;
    }

    /// <summary>Un monstruo recibió 'damage' de daño (ya descontadas las prevenciones).</summary>
    internal void OnMonsterTookDamage(CardData monster, int damage)
    {
        if (monster == null || damage <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        // Dark One: +N de ataque hasta el final del turno (si sigue vivo)
        if (monster.attackGainOnDamage > 0 && monster.health > 0)
            ApplyTemporaryAttackBuff(new TargetSelection { targetType = TargetType.Monster, targetMonsterCard = monster }, monster.attackGainOnDamage);
        TrackMonsterDamageHit(monster); // The Haunt: cada segunda vez en el turno, +1 al dado
        if (monster.rollWhenActiveDamages) FireDingle(monster); // Dingle
        if (monster.damageActiveChoosesHit) FireIsaacHit(monster); // Isaac!
        if (monster.damageHitsNonActive > 0) FireTumor(monster, monster.damageHitsNonActive); // Tumor
        HeadOfKeeperMonsterHit(); // Head of the Keeper: quien lo dañó gana 1¢
        FireSplashDamage(); // Splash Damage: quien lo dañó causa 1 de daño al jugador de su izquierda
        // Evil Twin / Dople: el mismo daño lo recibe el jugador a la izquierda (-1, el anterior en turno) o a la derecha (+1, el siguiente) del activo
        if (monster.mirrorDamageSeat != 0)
        {
            var target = SeatFromActive(monster.mirrorDamageSeat);
            if (target != null) ChangePlayerHealth(target, -damage);
        }
    }

    /// <summary>Jugador vivo a 'offset' asientos del activo (-1 = izquierda = anterior en turno; +1 = derecha = siguiente). Se saltan los muertos; nunca el propio activo.</summary>
    private PlayerData SeatFromActive(int offset)
    {
        int n = players.Count;
        if (n < 2 || offset == 0) return null;
        int step = offset > 0 ? 1 : -1;
        int i = currentPlayerIndex;
        for (int k = 0; k < n - 1; k++)
        {
            i = ((i + step) % n + n) % n;
            var p = players[i];
            if (p != null && p.health > 0) return p;
        }
        return null;
    }

    /// <summary>Resultado final de la última tirada de dado resuelta (de cualquier jugador y por cualquier motivo).</summary>
    private int _lastResolvedRoll;

    /// <summary>Multiplicador de los efectos "al morir" que se están resolviendo (Dinga: "Tira- gana X¢" doble).</summary>
    public int CurrentRewardMultiplier { get; private set; } = 1;

    /// <summary>Dinga: x2 si el último dado tirado antes de morir (el que lo mató) sacó el valor indicado.</summary>
    internal int DeathRewardMultiplier(CardData monster) =>
        monster != null && monster.doubleRewardOnAttackRoll > 0 && _lastResolvedRoll == monster.doubleRewardOnAttackRoll ? 2 : 1;

    internal const int KindGreedling = 58;     // Greedling: jugador que pierde 7¢
    internal const int KindGreedRichest = 59;  // Greed!: el más rico (o uno de los empatados) pierde todo

    /// <summary>Ataque efectivo de un monstruo (Gemini: +N mientras esté a 1 de vida).</summary>
    /// <summary>I Can See Forever!: mira N cartas de la cima del Loot, las reordena y luego lootea M.</summary>
    internal void BeginSeeForever(PlayerData player, CardData source, int count, int loot)
    {
        if (player == null) return;
        StartCoroutine(Busy(SeeForeverRoutine(player, source, count, loot)));
    }

    private System.Collections.IEnumerator SeeForeverRoutine(PlayerData player, CardData source, int count, int loot)
    {
        BeginDeckRearrange(player, DeckType.Loot, source, false, count);
        yield return null;
        while (_deckRearrange != null) yield return null; // ordenando (o se agotó su tiempo: queda como estaba)
        if (loot > 0 && player.health > 0) GiveLootCards(player, loot);
        yield return new WaitForSeconds(0.6f);
    }

    public static int MonsterAttack(CardData m)
    {
        if (m == null) return 0;
        int roomBonus = Instance != null && Instance.currentRoom != null && Instance.currentRoom.roomPassive == RoomPassive.MonstersAttackPlus1 ? 1 : 0; // Black Champions
        int others = 0; // Death's Head: los otros monstruos tienen +1 de ataque
        if (Instance != null) foreach (var o in Instance.VisibleMonsters()) if (o != null && o != m && o.othersAttackBonus > 0) others += o.othersAttackBonus;
        return m.attackDamage + (m.lowHealthAttackBonus > 0 && m.health == 1 ? m.lowHealthAttackBonus : 0) + roomBonus + others;
    }

    /// <summary>Greed: cada vez que causa daño de combate, cada jugador pierde N¢.</summary>
    internal void OnMonsterDealtCombatDamage(CardData monster)
    {
        if (monster == null || monster.combatDamageAllLoseCoins <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var p in PlayersInTurnOrder())
            if (p != null && p.coins > 0) ChangePlayerCoins(p, -Mathf.Min(monster.combatDamageAllLoseCoins, p.coins));
    }

    /// <summary>Gluttony: recibió daño de combate con una tirada de ataque de 6 → N de daño al jugador a la izquierda del activo.</summary>
    internal void OnMonsterCombatHit(CardData monster, int attackRoll, PlayerData attacker = null)
    {
        if (monster == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (monster.sixHitDamageLeft > 0 && attackRoll == 6)
        {
            var target = SeatFromActive(-1);
            if (target != null) ChangePlayerHealth(target, -monster.sixHitDamageLeft);
        }
        // Lust: cada vez que recibe daño de combate, causa N de daño al jugador atacante
        if (monster.combatHitDamageAttacker > 0 && attacker != null && attacker.health > 0)
            ChangePlayerHealth(attacker, -monster.combatHitDamageAttacker);
        if (monster.combatHitNextAttackMod != 0) AddNextAttackRollMod(attacker, monster.combatHitNextAttackMod, monster); // Parabite: -1 a su próxima tirada de ataque
    }

    /// <summary>Parabite / Round Worm / Polycephalus: +N/-N a la próxima tirada de ataque de 'p' este turno.</summary>
    internal void AddNextAttackRollMod(PlayerData p, int delta, CardData source)
    {
        if (p == null || delta == 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        p.nextAttackRollMod += delta;
        OnPlayerLootStateChanged?.Invoke(p); // dado en el tablero (rojo si es negativo)
        LogGame($"{LogName(p)} tiene {(delta > 0 ? "+" : "")}{delta} a su próxima tirada de ataque ({LogCard(source)})");
    }

    /// <summary>Se consume al hacer una tirada de ataque.</summary>
    internal int TakeNextAttackRollMod(PlayerData p)
    {
        if (p == null || p.nextAttackRollMod == 0) return 0;
        int n = p.nextAttackRollMod;
        p.nextAttackRollMod = 0;
        OnPlayerLootStateChanged?.Invoke(p);
        return n;
    }

    /// <summary>El monstruo de verdad le causó daño de combate a 'target' (no se previno): Mega Fatty se cura, Keeper Head le quita ¢.</summary>
    internal void OnMonsterHurtPlayerInCombat(CardData monster, PlayerData target, MonsterSlot slot, int dealt = 0)
    {
        if (monster == null || NetworkPrototypeHelper.IsRemoteClient) return;
        // Rage Creep: el mismo daño al jugador de la izquierda del activo
        if (monster.damageAlsoLeftOfActive && dealt > 0 && target != null && target == GetCurrentPlayer())
        {
            var left = SeatFromActive(-1);
            if (left != null && left != target && left.health > 0 && !IsRoundOneDead(left)) ChangePlayerHealth(left, -dealt);
        }
        if (monster.combatDamageNextAttackMod != 0) AddNextAttackRollMod(target, monster.combatDamageNextAttackMod, monster); // Round Worm: +1 a su próxima tirada de ataque
        if (monster.healOnCombatDamage > 0 && slot != null && slot.CurrentMonster == monster && MonsterSlotManager.Instance != null)
        {
            MonsterSlotManager.Instance.HealMonster(slot, monster.healOnCombatDamage);
            slot.PlayHealAnimation();
        }
        if (monster.combatDamageTargetLosesCoins > 0 && target != null && target.coins > 0)
            ChangePlayerCoins(target, -Mathf.Min(monster.combatDamageTargetLosesCoins, target.coins));
        if (monster.combatDamageTargetDiscardsLoot > 0 && target != null && HasLootInHand(target)) // Scolex
            BeginDiscardLootCount(target, monster.combatDamageTargetDiscardsLoot);
        if (monster.combatDamageOthersDamage > 0) // The Bloat: 1 de daño a cada jugador no activo
        {
            var active = GetCurrentPlayer();
            foreach (var p in PlayersInTurnOrder())
                if (p != null && p != active && p.health > 0) ChangePlayerHealth(p, -monster.combatDamageOthersDamage);
        }
    }

    /// <summary>Greedling: el jugador activo elige un jugador (con ¢), que pierde N¢.</summary>
    internal void BeginActiveChoosesLoseCoins(int amount)
    {
        var chooser = GetCurrentPlayer();
        if (chooser == null || amount <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o.coins > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(chooser, opts, i => { if (i >= 0 && i < opts.Count) ChangePlayerCoins(opts[i], -Mathf.Min(amount, opts[i].coins)); }, KindGreedling);
    }

    /// <summary>Greed!: el jugador activo elige al jugador con más ¢ (si hay empate, uno de ellos); ese pierde todo su ¢.</summary>
    internal void BeginRichestLosesAll()
    {
        var chooser = GetCurrentPlayer();
        if (chooser == null || NetworkPrototypeHelper.IsRemoteClient) return;
        int max = 0;
        foreach (var o in players) if (o != null) max = Mathf.Max(max, o.coins);
        if (max <= 0) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o.coins == max) opts.Add(o);
        System.Action<PlayerData> lose = t => { if (t != null && t.coins > 0) ChangePlayerCoins(t, -t.coins); };
        if (opts.Count == 1) { lose(opts[0]); return; }
        BeginPlayerPick(chooser, opts, i => { if (i >= 0 && i < opts.Count) lose(opts[i]); }, KindGreedRichest);
    }

    /// <summary>Famine: el jugador activo salta su próximo turno.</summary>
    internal void ActiveSkipsNextTurn()
    {
        var p = GetCurrentPlayer();
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        p.skipTurns++;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    /// <summary>Delirium: al morir no va al descarte; vuelve sano al mazo de monstruos como la carta N desde la cima (cima = índice 0).</summary>
    internal void ReturnDeadMonsterToDeck(CardData monster)
    {
        if (monster == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (monster.sourceScriptableObject != null)
        {
            monster.health = monster.sourceScriptableObject.health;
            monster.roomHealthBonus = 0;
            monster.attackDamage = monster.sourceScriptableObject.attackDamage;
            monster.diceRequirement = monster.sourceScriptableObject.diceRequirement;
        }
        var deck = GetDeck(DeckType.Monster);
        if (deck == null || deck.Contains(monster)) return;
        deck.Insert(Mathf.Clamp(monster.deathReturnDepth - 1, 0, deck.Count), monster);
    }

    /// <summary>
    /// Recompensa de N tesoros: cada uno va al tablero (GrantTreasureToPlayer), uno tras otro para que no se pisen las animaciones.
    /// Hay una sola fila para todos: si se reparten tesoros a varios jugadores (Gus: cada jugador +1, en orden de turno), cada
    /// revelado espera a que termine el anterior.
    /// </summary>
    internal void GrantTreasuresStaggered(PlayerData p, int n)
    {
        if (p == null || n <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        if (!_treasureQueueRunning && _treasureQueue.Count == 0 && !TreasureRevealActive)
        {
            // nada en curso: salen ya, todos juntos (se revelan en grupo, uno al lado del otro, hasta 5)
            int now = Mathf.Min(n, MaxRevealsAtOnce);
            for (int i = 0; i < now; i++) GrantTreasureToPlayer(p);
            n -= now;
        }
        for (int i = 0; i < n; i++) _treasureQueue.Add(p);
        _treasureGrantsPending = _treasureQueue.Count;
        if (_treasureQueue.Count > 0 && !_treasureQueueRunning) StartCoroutine(Busy(GrantTreasureQueueRoutine()));
    }

    /// <summary>Tesoros de recompensa que aún no salieron (la consulta de cambiar de habitación espera a que salgan todos).</summary>
    private int _treasureGrantsPending;
    private readonly List<PlayerData> _treasureQueue = new List<PlayerData>();
    private bool _treasureQueueRunning;

    private System.Collections.IEnumerator GrantTreasureQueueRoutine()
    {
        _treasureQueueRunning = true;
        try
        {
            while (_treasureQueue.Count > 0)
            {
                // Espera a que la animación del tesoro anterior (revelado grande + vuelo al tablero) termine del todo
                yield return new WaitForSeconds(0.3f);
                float w = 0f;
                while (TreasureRevealActive && w < 12f) { w += GameClock.DeltaTime; yield return null; }
                yield return new WaitForSeconds(0.25f);
                if (_treasureQueue.Count == 0) break;
                // Los seguidos del mismo jugador salen juntos (revelado en grupo, hasta 5)
                var next = _treasureQueue[0];
                int k = 0;
                while (k < MaxRevealsAtOnce && _treasureQueue.Count > 0 && _treasureQueue[0] == next) { _treasureQueue.RemoveAt(0); k++; }
                _treasureGrantsPending = _treasureQueue.Count;
                if (next != null) for (int i = 0; i < k; i++) GrantTreasureToPlayer(next);
            }
        }
        finally { _treasureQueueRunning = false; _treasureQueue.Clear(); _treasureGrantsPending = 0; }
    }

    /// <summary>¿Queda alguna recompensa por mostrarse? (tesoros en camino, un alma global ganándose o por ganarse)</summary>
    internal bool RewardsStillShowing()
    {
        if (_treasureGrantsPending > 0 || TreasureRevealActive || _bonusSoulAwarding || SoulFlightActive) return true;
        // Un alma global que alguien ya cumple pero que el vigilante aún no entregó (revisa cada 0,2 s)
        for (int i = 0; i < _bonusSouls.Count && i < _bonusSoulWinner.Count; i++)
            if (_bonusSoulWinner[i] < 0 && players.Exists(pl => pl != null && MeetsBonusSoul(pl, _bonusSouls[i]))) return true;
        return false;
    }

    /// <summary>Death: el jugador activo elige un jugador vivo y lo mata.</summary>
    internal void BeginActiveKillPlayer()
    {
        var chooser = GetCurrentPlayer();
        if (chooser == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && o.health > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(chooser, opts, i => { if (i >= 0 && i < opts.Count) KillPlayer(opts[i]); }, KindDeathKill);
    }

    /// <summary>Dank Globin: el jugador activo elige un jugador (con Loot en la mano), que descarta N cartas de Loot (las elige él).</summary>
    internal void BeginActiveForceDiscard(int count)
    {
        var chooser = GetCurrentPlayer();
        if (chooser == null || NetworkPrototypeHelper.IsRemoteClient) return;
        var opts = new List<PlayerData>();
        foreach (var o in players) if (o != null && LootInHand(o).Count > 0) opts.Add(o);
        if (opts.Count == 0) return;
        BeginPlayerPick(chooser, opts, i => { if (i >= 0 && i < opts.Count) BeginDiscardLootCount(opts[i], Mathf.Max(1, count)); }, KindDankGlobin);
    }

    /// <summary>Monster Manual: nombre del monstruo que 'p' debe atacar este turno (null si no hay).</summary>
    public string ForcedAttackMonsterNameFor(PlayerData p) =>
        _forcedAttackMonster != null && p != null && p == GetCurrentPlayer() && p.health > 0 ? _forcedAttackMonster.cardName : null;
}
