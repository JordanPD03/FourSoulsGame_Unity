using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Conecta los eventos de la partida con los sonidos (AudioManager). Escucha al GameManager de la escena actual (se vuelve a
/// suscribir si cambia, p.ej. en una revancha). Los eventos usados también se disparan en los clientes, así que todos oyen lo mismo.
/// Dados, golpes a monstruos, vuelo de monstruos al descarte y tesoros revelados suenan desde su propia animación.
/// </summary>
public class GameAudioHooks : MonoBehaviour
{
    private GameManager _gm;
    private readonly Dictionary<int, int> _health = new Dictionary<int, int>();
    private readonly Dictionary<int, int> _coins = new Dictionary<int, int>();
    private bool _bossMusic;

    private void Update()
    {
        var gm = GameManager.Instance;
        if (gm != _gm)
        {
            Unsubscribe();
            _gm = gm;
            if (_gm != null) Subscribe();
        }
        if (_gm != null && Time.unscaledTime >= _nextPoll) { _nextPoll = Time.unscaledTime + 0.1f; PollStatus(); }
    }

    // ---------------------------------------------------------------- Bufos / debufos / prevención de daño

    private struct Status
    {
        public int roll, atkTemp, hpTemp, attack, maxHp, extraTurns, extraLoot, extraAttacks, doubleLoot, rollBuffs;
        public bool unlimitedLoot, jailShield;
        public int telepathy, redCandle, spider, crystal; // bufos con número / icono (Telepathy for Dummies, Red Candle, Mutant Spider, Crystal Ball)
        public int skip, mustAttack;
        public int prevent, cap; public bool shield, reduce1, holy;
    }

    private readonly Dictionary<int, Status> _status = new Dictionary<int, Status>();
    private float _nextPoll, _quietUntil;
    private bool _turnsStarted; // hasta el primer turno (reparto de personajes, objetos iniciales) los cambios de estadísticas no suenan

    private static Status Read(PlayerData p)
    {
        int rb = 0;
        if (p.tempRollBuffs != null) foreach (var kv in p.tempRollBuffs) rb += kv.Value;
        return new Status
        {
            roll = p.tempRollBonus, atkTemp = p.tempAttackBonus, hpTemp = p.tempHealthBonus, attack = p.attackDamage, maxHp = p.maxHealth,
            extraTurns = p.extraTurns, extraLoot = p.extraLootPlaysGranted, extraAttacks = p.extraAttacksGranted + p.optionalExtraAttacks,
            doubleLoot = p.doubleLootStacks, rollBuffs = rb, unlimitedLoot = p.unlimitedLootPlays, jailShield = p.jailShield,
            skip = p.skipTurns, mustAttack = p.mustAttackAny + p.mustAttackDeck,
            telepathy = p.telepathyNumber, redCandle = p.redCandleNumber, spider = p.mutantSpiderPending, crystal = p.crystalBallNumber,
            prevent = p.damagePrevention, cap = p.damageInstanceCap, shield = p.damageShield, reduce1 = p.damageReduceTo1, holy = p.holyCardShield,
        };
    }

    /// <summary>
    /// Compara el estado de cada jugador con el anterior: algo bueno nuevo → "thumbs up"; algo malo nuevo → "thumbs down";
    /// prevención de daño nueva → "soul_heart". Lo que vuelve a la normalidad (fin de turno, bufo gastado) no suena.
    /// </summary>
    private void PollStatus()
    {
        bool up = false, down = false, prevent = false, charged = false, discharged = false;
        _seenItems.Clear();
        foreach (var p in _gm.GetAllPlayers())
        {
            if (p == null) continue;
            // objetos activos: listo → girado = descarga; girado → listo = carga
            foreach (var it in p.activeItems)
            {
                if (it == null) continue;
                _seenItems.Add(it);
                if (_itemReady.TryGetValue(it, out var wasReady) && wasReady != it.isReady) // la recarga al empezar el turno también suena
                {
                    if (it.isReady) charged = true; else discharged = true;
                }
                _itemReady[it] = it.isReady;
            }
            var now = Read(p);
            if (!_status.TryGetValue(p.playerId, out var was)) { _status[p.playerId] = now; continue; }
            _status[p.playerId] = now;
            if (Time.unscaledTime < _quietUntil || !_turnsStarted) continue; // preparación (personajes, objeto de Eden...): sin sonidos de bufo
            // temporales: suben por encima de 0 = bufo; bajan por debajo de 0 = debufo
            if (now.roll > was.roll && now.roll > 0 || now.rollBuffs > was.rollBuffs && now.rollBuffs > 0) up = true;
            if (now.roll < was.roll && now.roll < 0 || now.rollBuffs < was.rollBuffs && now.rollBuffs < 0) down = true;
            if (now.atkTemp > was.atkTemp && now.atkTemp > 0 || now.hpTemp > was.hpTemp && now.hpTemp > 0) up = true;
            if (now.atkTemp < was.atkTemp && now.atkTemp < 0) down = true;
            if (now.attack > was.attack || now.maxHp > was.maxHp) up = true;
            if (now.attack < was.attack || now.maxHp < was.maxHp) down = true;
            if (now.extraTurns > was.extraTurns || now.extraLoot > was.extraLoot || now.doubleLoot > was.doubleLoot || (now.unlimitedLoot && !was.unlimitedLoot) || (now.jailShield && !was.jailShield)) up = true; // Get Out of Jail Card
            if (now.extraAttacks > was.extraAttacks && now.mustAttack <= was.mustAttack) up = true; // un ataque extra obligatorio (Blood Lust) no es un bufo
            if (now.skip > was.skip || now.mustAttack > was.mustAttack) down = true;
            // prevenir daño (Soul Heart, Yum Heart, Dagaz, Guppy's Paw, Host Hat…) → corazón de alma
            if (now.prevent > was.prevent || (now.cap > 0 && now.cap != was.cap) || (now.shield && !was.shield) || (now.holy && !was.holy)) prevent = true; // Holy Card / Holy Mantle
            // "reduce el daño a 1" (Mom's Bra) no es una prevención: bufo normal
            if (now.reduce1 && !was.reduce1) up = true;
            if ((now.telepathy > 0 && now.telepathy != was.telepathy) || (now.redCandle > 0 && now.redCandle != was.redCandle) || now.spider > was.spider || (now.crystal > 0 && now.crystal != was.crystal)) up = true;
        }
        if (_itemReady.Count > _seenItems.Count * 2 + 16) // limpia objetos que ya no están en juego
        {
            var gone = new List<CardData>();
            foreach (var k in _itemReady.Keys) if (!_seenItems.Contains(k)) gone.Add(k);
            foreach (var k in gone) _itemReady.Remove(k);
        }
        if (discharged) AudioManager.Play("battery discharge", 1f, 0.03f, 0.2f);
        if (charged) AudioManager.Play("battery charge", 1f, 0.03f, 0.3f);
        if (prevent) AudioManager.Play(SfxSoulHeart, 1f, 0.02f, 0.3f);
        if (down) AudioManager.Play(SfxDebuff, 1f, 0.02f, 0.3f);
        else if (up) AudioManager.Play(SfxBuff, 1f, 0.02f, 0.3f);
    }

    private readonly Dictionary<CardData, bool> _itemReady = new Dictionary<CardData, bool>();
    private readonly HashSet<CardData> _seenItems = new HashSet<CardData>();

    private const string SfxBuff = "thumbs up", SfxDebuff = "thumbs down", SfxSoulHeart = "soul_heart";


    private void OnDestroy() { Unsubscribe(); }

    private void Subscribe()
    {
        _health.Clear();
        _coins.Clear();
        _status.Clear();
        _itemReady.Clear();
        _bossMusic = false;
        _gm.OnPlayerTurnChanged += OnTurn;
        _gm.OnPlayerHealthChanged += OnHealth;
        _gm.OnPlayerCoinsChanged += OnCoins;
        CoinGainAnimator.CoinGainStarted -= OnCoinAnim; CoinGainAnimator.CoinGainStarted += OnCoinAnim;
        _gm.OnPlayerDied += OnDied;
        _gm.OnCoinsPaid += OnPaid;
        _gm.OnCardDrawn += OnDrawn;
        _gm.OnChainLinkAdded += OnLink;
        _gm.OnCardDiscarded += OnDiscarded;
        _gm.OnChainLinkResolving += OnLinkResolving;
        _gm.OnTrinketGained += OnTrinket;
        _gm.OnChainLinkResolved += OnLinkResolved;
        _gm.OnChainLinkCancelled += OnCancelled;
        _gm.OnSoulCollected += OnSoul;
        _gm.OnTreasurePurchased += OnPurchase;
        _gm.OnCombatStarted += OnCombatStart;
        _gm.OnCombatEnded += OnCombatEnd;
        _gm.OnRoomChanged += OnRoom;
        _gm.OnChatMessage += OnChat;
        _gm.OnPlayerWon += OnWon;
    }

    private void Unsubscribe()
    {
        if (_gm == null) return;
        _gm.OnPlayerTurnChanged -= OnTurn;
        _gm.OnPlayerHealthChanged -= OnHealth;
        _gm.OnPlayerCoinsChanged -= OnCoins;
        CoinGainAnimator.CoinGainStarted -= OnCoinAnim;
        _gm.OnPlayerDied -= OnDied;
        _gm.OnCoinsPaid -= OnPaid;
        _gm.OnCardDrawn -= OnDrawn;
        _gm.OnChainLinkAdded -= OnLink;
        _gm.OnCardDiscarded -= OnDiscarded;
        _gm.OnChainLinkResolving -= OnLinkResolving;
        _gm.OnTrinketGained -= OnTrinket;
        _gm.OnChainLinkResolved -= OnLinkResolved;
        _gm.OnChainLinkCancelled -= OnCancelled;
        _gm.OnSoulCollected -= OnSoul;
        _gm.OnTreasurePurchased -= OnPurchase;
        _gm.OnCombatStarted -= OnCombatStart;
        _gm.OnCombatEnded -= OnCombatEnd;
        _gm.OnRoomChanged -= OnRoom;
        _gm.OnChatMessage -= OnChat;
        _gm.OnPlayerWon -= OnWon;
        _gm = null;
    }

    private PlayerData Me => _gm != null ? _gm.LocalChatPlayer() : null;

    private void OnTurn(int index)
    {
        _quietUntil = Time.unscaledTime + 1.5f; // al cambiar de turno se reinician los bufos del turno: eso no suena
        _turnsStarted = true;
        foreach (var q in _gm.GetAllPlayers()) // primeros valores conocidos: desde aquí cada cambio suena
        {
            if (q == null) continue;
            if (!_health.ContainsKey(q.playerId)) _health[q.playerId] = q.health;
            if (!_coins.ContainsKey(q.playerId)) _coins[q.playerId] = q.coins;
        }
        var p = _gm.GetPlayer(index);
        AudioManager.Play(p != null && p == Me ? "your_turn" : "turn_start");
    }

    private void OnHealth(PlayerData p, int hp)
    {
        if (p == null) return;
        bool had = _health.TryGetValue(p.playerId, out var before);
        _health[p.playerId] = hp;
        if (!had || before == hp) return;
        if (hp < before)
        {
            if (_gm != null && _gm.MaxHealthClampFrame == Time.frameCount) return; // terminó un bufo de vida (The Lovers...): no es daño
            if (ExplosiveSourceNow()) PlayExplosion();
            if (hp > 0) AudioManager.Play("Hurt_grunt", 1f, 0.03f, 0.1f); // a 0 suena la muerte (OnDied)
        }
        else AudioManager.PlayAny(HealSfx, 1f, 0.04f, 0.1f); // curación
    }

    private void OnCoins(PlayerData p, int c)
    {
        if (p == null) return;
        bool had = _coins.TryGetValue(p.playerId, out var before);
        _coins[p.playerId] = c;
        if (!had || before == c) return;
        if (c > before)
        {
            if (_gm != null && _gm.CoinGainAnimDeferred)
            {
                // Two of Diamonds / monedas de Loot: la animación espera a que la carta llegue al descarte; el sonido, con ella
                _deferredCoinSfx[p.playerId] = Mathf.Min(c - before, 4);
                StartCoroutine(DeferredCoinSfxFallback(p.playerId));
            }
            else StartCoroutine(CoinPickups(Mathf.Min(c - before, 4))); // 1, 2, 3 o 4 (máximo) monedas seguidas
        }
        else StartCoroutine(CoinLossSfx(p.playerId)); // pierde monedas: suena solo si NO fue un pago (compra, costo)
    }

    private readonly Dictionary<int, float> _lastPaid = new Dictionary<int, float>();

    /// <summary>
    /// Perder monedas suena a "debufo", pero un pago (compra, costo de objeto/habitación) ya suena "coininsert".
    /// El aviso del pago llega justo después del cambio de monedas (en los clientes, en otro RPC): se espera un momento antes de decidir.
    /// </summary>
    private System.Collections.IEnumerator CoinLossSfx(int playerId)
    {
        float t0 = Time.unscaledTime;
        yield return new WaitForSecondsRealtime(0.35f);
        if (_lastPaid.TryGetValue(playerId, out var paidAt) && paidAt >= t0 - 0.35f) yield break; // fue un pago
        AudioManager.Play(SfxDebuff, 1f, 0.03f, 0.2f);
    }

    private void OnDied(PlayerData p) => AudioManager.Play("Isaac_dies_new", 1f, 0.02f, 0.2f);
    private void OnPaid(PlayerData p)
    {
        if (p != null) _lastPaid[p.playerId] = Time.unscaledTime;
        AudioManager.Play("coininsert", 1f, 0.03f, 0.15f);
    }
    private void OnDrawn(PlayerData p, CardData c) => AudioManager.Play("book page turn", 0.9f, 0.06f, 0.07f);

    private readonly Dictionary<int, int> _deferredCoinSfx = new Dictionary<int, int>();

    private void OnCoinAnim(PlayerData p, int amount)
    {
        if (p == null || !_deferredCoinSfx.TryGetValue(p.playerId, out var n)) return;
        _deferredCoinSfx.Remove(p.playerId);
        StartCoroutine(CoinPickups(n));
    }

    /// <summary>Si la animación nunca arranca (se canceló), el sonido suena igual a los pocos segundos.</summary>
    private System.Collections.IEnumerator DeferredCoinSfxFallback(int playerId)
    {
        yield return new WaitForSecondsRealtime(3f);
        if (!_deferredCoinSfx.TryGetValue(playerId, out var n)) yield break;
        _deferredCoinSfx.Remove(playerId);
        StartCoroutine(CoinPickups(n));
    }

    private System.Collections.IEnumerator CoinPickups(int n)
    {
        for (int i = 0; i < n; i++)
        {
            AudioManager.Play("pickup_penny_02", 1f, 0.06f, 0.04f);
            yield return new WaitForSecondsRealtime(0.09f);
        }
    }

    public static readonly string[] MonsterGruntSfx =
    {
        "monster grunt", "monster grunt b", "monster grunt 1a", "monster grunt 1b", "monster grunt 2a",
        "monster grunt 2b", "monster grunt 4a", "monster grunt 4 b", "monster grunt 5", "monster grunt 5b",
    };
    /// <summary>Jefe = monstruo que da almas (Peep, Monstro…); en los datos los jefes son tipo Monstruo con recompensa de alma.</summary>
    public static bool IsBoss(CardData m) => m != null && (m.cardType == CardType.Boss || m.rewardSoulsMax > 0 || m.rewardSoulsMin > 0);

    /// <summary>Carta del mazo de monstruos que se dio vuelta en su espacio: monstruo → rugido; maldición → "satan room appear";
    /// evento → "devil_card", salvo los cofres (Chest, Gold Chest, Dark Chest, Cursed Chest…) → "chest drop 1".</summary>
    public static void PlayMonsterRevealed(CardData m)
    {
        if (m == null) return;
        if (m.monsterKind == MonsterKind.Curse) AudioManager.Play("satan room appear", 0.9f, 0f, 0.2f);
        else if (m.monsterKind == MonsterKind.Event) AudioManager.Play(IsChestEvent(m) ? "chest drop 1" : "devil_card", 0.9f, 0.02f, 0.2f);
        else AudioManager.PlayAny(MonsterRoarSfx, 0.9f, 0.05f, 0.15f);
    }

    public static bool IsChestEvent(CardData m) =>
        m != null && m.monsterKind == MonsterKind.Event && !string.IsNullOrEmpty(m.cardName) && m.cardName.IndexOf("chest", System.StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>Un cofre (evento) hace su efecto: se abre.</summary>
    private void OnLinkResolving(ChainLink l)
    {
        if (l != null && l.kind == ChainLinkKind.Trigger && IsChestEvent(l.card)) AudioManager.Play("chest open 1", 1f, 0.02f, 0.3f);
    }

    private static readonly string[] HealSfx = { "boss 2 bubbles", "boss 2 bubbles 1" };

    public static readonly string[] MonsterRoarSfx =
    {
        "monster roar", "monster roar 1", "monster roar 2", "monster roar 3", "monster roar 4",
        "monster roar 5", "monster roar 7", "monster roar 8", "monster roar 02", "monster roar 03",
    };

    public static readonly string[] DeathSmallSfx = { "death burst small", "death burst small 2", "death burst small 3" };
    public static readonly string[] DeathLargeSfx = { "death_burst_large_0", "death_burst_large_2" };

    private void OnLink(ChainLink l, int pos)
    {
        if (l == null) return;
        if (l.kind == ChainLinkKind.Loot)
        {
            AudioManager.Play(SfxLootUse, 1f, 0.05f, 0.08f); // usar una carta de Loot
            if (l.card != null) _lootUsedAt[l.card.cardName ?? ""] = Time.unscaledTime;
        }
        else if (l.kind == ChainLinkKind.ItemAbility)
        {
            AudioManager.Play("item_use");
            if (HasCost(l, ItemActivationCostType.PayHealth)) AudioManager.Play("blood bank touched", 1f, 0.02f, 0.2f); // donar vida (Blood Donation, Devil Beggar…)
        }
    }

    /// <summary>Se resolvió un objeto/habitación que se pagó con monedas (o dando un objeto): suena la recompensa.</summary>
    private void OnLinkResolved(ChainLink l, ChainLinkState state)
    {
        if (l == null || state != ChainLinkState.Resolved || l.kind != ChainLinkKind.ItemAbility) return;
        if (HasCost(l, ItemActivationCostType.PayCoins) || HasCost(l, ItemActivationCostType.GiveItem))
            AudioManager.PlayAny(SlotSpawnSfx, 1f, 0.03f, 0.2f); // Beggar, Slot Machine, Donation Machine, Battery Bum…
    }

    private static readonly string[] SlotSpawnSfx = { "slotspawn 0", "slotspawn1", "slotspawn 2" };

    /// <summary>¿La habilidad de este eslabón tiene ese costo? (si no se sabe cuál de las habilidades fue, basta con que alguna lo tenga)</summary>
    private static bool HasCost(ChainLink l, ItemActivationCostType cost)
    {
        var abs = l.card != null ? l.card.abilities : null;
        if (abs == null || abs.Count == 0) return false;
        if (l.abilityIndex >= 0 && l.abilityIndex < abs.Count) return abs[l.abilityIndex] != null && abs[l.abilityIndex].costType == cost;
        foreach (var a in abs) if (a != null && a.costType == cost) return true;
        return false;
    }

    private void OnCancelled(ChainLink l)
    {
        AudioManager.Play(SfxDebuff, 1f, 0.03f, 0.2f); // efecto cancelado
        if (l != null && l.card != null && l.kind == ChainLinkKind.Loot) _lootUsedAt[l.card.cardName ?? ""] = Time.unscaledTime; // va al descarte: no es un "descartar"
    }

    private void OnTrinket(PlayerData p, CardData c) => AudioManager.Play("power up 3", 0.9f, 0f, 0.2f); // un Trinket se vuelve objeto

    public const string SfxLootUse = "paper_in", SfxLootDiscard = "paper_out", SfxToDeck = "paper_in";
    private readonly Dictionary<string, float> _lootUsedAt = new Dictionary<string, float>();

    /// <summary>Descartar una carta de Loot (de la mano, por efecto, por exceso, como costo…). La que va al descarte porque se usó no suena aquí.</summary>
    private void OnDiscarded(PlayerData p, CardData c)
    {
        if (c == null || c.cardType != CardType.Loot) return;
        StartCoroutine(DiscardSoundAfterCheck(c.cardName ?? "", Time.unscaledTime));
    }

    // Al jugar una carta de un solo uso, su descarte llega un instante ANTES que el eslabón: se espera un poco para saber si se usó
    private System.Collections.IEnumerator DiscardSoundAfterCheck(string name, float at)
    {
        yield return new WaitForSecondsRealtime(0.25f);
        if (_lootUsedAt.TryGetValue(name, out var t) && Mathf.Abs(t - at) < 4f) { _lootUsedAt.Remove(name); yield break; }
        AudioManager.Play(SfxLootDiscard, 1f, 0.05f, 0.06f);
    }
    private void OnSoul(PlayerData p, CardData c) => AudioManager.Play("Dogma_angel_transform_end", 1f, 0f, 0.3f);

    // ---------------------------------------------------------------- Explosiones

    private static readonly string[] ExplosionSfx = { "boss explosions 0", "boss explosions 1", "boss expolsions 2" };
    // cartas cuyo daño es una explosión (se busca el texto en el nombre de la carta que se está resolviendo en la cadena)
    private static readonly string[] ExplosiveNames = { "bomb", "boom", "the tower", "curse of the tower", "bob's brain", "remote detonator", "ipecac", "kamikaze", "explos" };

    /// <summary>¿El daño que se está haciendo ahora viene de una explosión? (bombas, Troll Bombs, The Tower, Bob's Brain, Mr. Boom…)</summary>
    public static bool ExplosiveSourceNow()
    {
        var gm = GameManager.Instance;
        var link = gm != null ? gm.Chain.CurrentLink : null;
        if (link == null) return false;
        // La carta del eslabón; en una tirada, la carta que la pidió (Curse of the Tower tira y el daño sale del resultado); y la etiqueta
        return IsExplosiveName(link.card != null ? link.card.cardName : null)
            || IsExplosiveName(link.sourceCard != null ? link.sourceCard.cardName : null)
            || IsExplosiveName(link.label);
    }

    private static bool IsExplosiveName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        name = name.ToLowerInvariant();
        foreach (var k in ExplosiveNames) if (name.Contains(k)) return true;
        return false;
    }

    public static void PlayExplosion()
    {
        AudioManager.Play(ExplosionSfx[Random.Range(0, ExplosionSfx.Length)], 1f, 0.05f, 0.08f);
    }
    // de la tienda (carta ya boca arriba): "power up 7". Del mazo suena en la revelación del tesoro (power up 4 + choir)
    private void OnPurchase(PlayerData p, CardData c, int slot) { if (slot >= 0) AudioManager.Play("power up 7", 0.9f, 0f, 0.3f); }
    private void OnRoom(CardData oldRoom, CardData newRoom, bool initial) { if (newRoom != null && !initial) AudioManager.Play("unlock", 1f, 0.02f, 0.3f); }

    private void OnChat(int playerIndex, string text)
    {
        var me = Me;
        if (me == null || playerIndex != me.playerId) AudioManager.Play("pop_impact_15", 0.8f, 0.02f, 0.3f);
    }

    private bool _combatVsBoss;

    private void OnCombatStart(PlayerData p, MonsterSlot slot)
    {
        var m = slot != null ? slot.CurrentMonster : null;
        _combatVsBoss = IsBoss(m);
        AudioManager.Play(_combatVsBoss ? "castleportcullis" : "door heavy close", 1f, 0.02f, 0.3f); // entras a la sala y la puerta se cierra
        if (_pendingBossMusic != null) { StopCoroutine(_pendingBossMusic); _pendingBossMusic = null; }
        if (!_combatVsBoss) return;
        // Mom's Eye Shadow: otro jugador puede cambiar el monstruo atacado → la música de jefe espera a que se resuelva la cadena
        if (OtherHasEyeShadow(p)) { _pendingBossMusic = StartCoroutine(BossMusicWhenChainIdle(slot)); return; }
        _bossMusic = true;
        AudioManager.StartBossMusic(1.5f);
    }

    private Coroutine _pendingBossMusic;

    private bool OtherHasEyeShadow(PlayerData attacker)
    {
        foreach (var o in _gm.GetAllPlayers())
        {
            if (o == null || o == attacker) continue;
            foreach (var c in o.passiveItems) if (c != null && GameManager.CleanCardName(c.cardName) == "Mom's Eye Shadow") return true;
            foreach (var c in o.activeItems) if (c != null && GameManager.CleanCardName(c.cardName) == "Mom's Eye Shadow") return true;
        }
        return false;
    }

    private System.Collections.IEnumerator BossMusicWhenChainIdle(MonsterSlot slot)
    {
        float idleSince = -1f;
        while (true)
        {
            yield return null;
            if (_gm == null || !_gm.IsInCombatNow) { _pendingBossMusic = null; yield break; }
            if (_gm.ActionsBlockedByChain) { idleSince = -1f; continue; }
            if (idleSince < 0f) idleSince = Time.unscaledTime;
            if (Time.unscaledTime - idleSince >= 0.4f) break;
        }
        _pendingBossMusic = null;
        if (!_combatVsBoss || slot == null || !IsBoss(slot.CurrentMonster)) yield break; // lo cambiaron por un monstruo normal
        _bossMusic = true;
        AudioManager.StartBossMusic(1.5f);
    }

    private void OnCombatEnd(PlayerData p, MonsterSlot slot)
    {
        AudioManager.Play(_combatVsBoss ? "metaldooropen" : "door heavy open", 1f, 0.02f, 0.3f); // termina el ataque: se abre la puerta
        _combatVsBoss = false;
        if (_pendingBossMusic != null) { StopCoroutine(_pendingBossMusic); _pendingBossMusic = null; }
        if (!_bossMusic) return;
        _bossMusic = false;
        AudioManager.EndBossMusic(); // suena el cierre de la pista de jefe y vuelve la música de la partida donde se quedó
    }

    private void OnWon(PlayerData p)
    {
        _bossMusic = false;
        AudioManager.PlayMusic(AudioManager.VictoryTrack, 0.4f);
    }
}
