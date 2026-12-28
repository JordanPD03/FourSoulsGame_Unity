using System.Collections.Generic;
using UnityEngine;

/// <summary>Monstruos del lote R: Curse of Impulse, Cursed Globin, Cursed Tumor, Flaming Hopper, Globin y Dingle.</summary>
public partial class GameManager
{
    private int _monsterSelfFx; // >0 mientras un monstruo se daña/cura por su propio efecto (no cuenta como daño del jugador activo: Dingle)

    private MonsterSlot SlotHolding(CardData m)
    {
        if (m == null || MonsterSlotManager.Instance == null) return null;
        foreach (var s in MonsterSlotManager.Instance.GetAllSlots())
            if (s != null && s.HasMonster() && s.GetMonsterData() == m) return s;
        return null;
    }

    private void MonsterSelfDamage(MonsterSlot slot, int amount)
    {
        if (slot == null || !slot.HasMonster() || MonsterSlotManager.Instance == null) return;
        _monsterSelfFx++;
        try { MonsterSlotManager.Instance.DamageMonster(slot, amount); }
        finally { _monsterSelfFx = Mathf.Max(0, _monsterSelfFx - 1); }
    }

    private void MonsterSelfHeal(MonsterSlot slot, int amount)
    {
        if (slot == null || !slot.HasMonster() || MonsterSlotManager.Instance == null) return;
        MonsterSlotManager.Instance.HealMonster(slot, amount);
        slot.PlayHealAnimation();
    }

    // ---------------------------------------------------------------- Cursed Globin

    /// <summary>Cursed Globin: cada monstruo en juego se cura en N.</summary>
    internal void HealAllMonsters(int amount, CardData source)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || MonsterSlotManager.Instance == null || amount <= 0) return;
        LogGame($"Cada monstruo se cura en {amount} ({LogCard(source)})");
        foreach (var s in MonsterSlotManager.Instance.GetAllSlots())
        {
            if (s == null || !s.HasMonster()) continue;
            var m = s.GetMonsterData();
            if (!IsMonsterLike(m) || IsMonsterDying(m)) continue;
            MonsterSelfHeal(s, amount);
        }
    }

    // ---------------------------------------------------------------- Curse of Impulse

    /// <summary>Curse of Impulse: al final de su turno, desactiva cada objeto que controla y a su personaje.</summary>
    internal void ImpulseTapAll(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null) return;
        bool any = false;
        foreach (var it in p.activeItems)
        {
            if (it == null || !it.isReady || IsCurse(it) || it.cardType == CardType.Soul) continue;
            it.isReady = false;
            OnItemStateChanged?.Invoke(p, it);
            any = true;
        }
        if (p.characterAbilityReady) { p.characterAbilityReady = false; any = true; OnPlayerLootStateChanged?.Invoke(p); }
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var board) && board != null) board.ForceRefreshItems();
        if (any) LogGame($"{LogName(p)} desactiva cada objeto y su personaje ({LogCardName("Curse of Impulse")})");
    }

    // ---------------------------------------------------------------- Globin

    /// <summary>Globin: cada vez que llega a 1♥, el jugador activo tira: 1-4 recibe 1 de daño; 5-6 se cura en 2.</summary>
    internal void FireGlobinAtOne(CardData m)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || m == null) return;
        var active = GetCurrentPlayer();
        if (active == null) return;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = m, label = $"{m.cardName}: llegó a 1♥, el jugador activo tira" };
        link.resolve = () =>
        {
            if (SlotHolding(m) == null || IsMonsterDying(m)) return true;
            RollDice(6, v =>
            {
                var slot = SlotHolding(m);
                if (slot == null || IsMonsterDying(m)) return;
                if (v <= 4) { LogGame($"{LogCard(m)} recibe 1 de daño ({v})"); MonsterSelfDamage(slot, 1); }
                else { LogGame($"{LogCard(m)} se cura en 2 ({v})"); MonsterSelfHeal(slot, 2); }
            }, active);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Dingle

    /// <summary>Dingle: cada vez que el jugador activo le causa daño (y sigue vivo), el activo tira: 1-2 recibe 1 de daño; 3-4 cada jugador recibe 1; 5-6 Dingle recibe 1.</summary>
    private void FireDingle(CardData m)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || m == null || _monsterSelfFx > 0 || m.health <= 0) return;
        var active = GetCurrentPlayer();
        if (active == null || MonsterDamageSource() != active) return; // solo el daño que causa el jugador activo
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = m, label = $"{m.cardName}: {active.playerName} le causó daño, tira" };
        link.resolve = () =>
        {
            if (SlotHolding(m) == null || IsMonsterDying(m)) return true;
            RollDice(6, v =>
            {
                if (v <= 2) { if (active.health > 0) ChangePlayerHealth(active, -1); }
                else if (v <= 4)
                {
                    LogGame($"Cada jugador recibe 1 de daño ({LogCard(m)})");
                    foreach (var p in PlayersInTurnOrder()) if (p != null && p.health > 0) ChangePlayerHealth(p, -1);
                }
                else
                {
                    var slot = SlotHolding(m);
                    if (slot != null && !IsMonsterDying(m)) { LogGame($"{LogCard(m)} recibe 1 de daño ({v})"); MonsterSelfDamage(slot, 1); }
                }
            }, active);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Holy Bony

    /// <summary>Holy Bony: quien tiró el 6 puede mirar las N cartas de la cima de un mazo y ponerlas en cualquier orden.</summary>
    internal void BeginHolyBony(PlayerData p, CardData source, int count)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        BeginChoice(p, ChoiceSetDeck, 5, idx =>
        {
            if (idx < 0) return; // "puede": no quiso
            var deck = DeckFromIndex(idx);
            if (GetDeck(deck).Count == 0) return;
            BeginDeckRearrange(p, deck, source, false, Mathf.Max(1, count));
        });
    }

    // ---------------------------------------------------------------- Holy Chest

    private readonly HashSet<CardData> _eventBecameSoul = new HashSet<CardData>();

    /// <summary>Holy Chest (6): el evento se convierte en un alma para quien lo resolvió (no va al descarte).</summary>
    internal void EventBecomesSoul(PlayerData p, CardData ev)
    {
        if (p == null || ev == null || NetworkPrototypeHelper.IsRemoteClient) return;
        AddSouls(p, 1, ev);
        if (HasSoulCard(p, ev)) { _eventBecameSoul.Add(ev); LogGame($"{LogCard(ev)} se convierte en un alma para {LogName(p)}"); }
    }

    /// <summary>¿El evento se convirtió en un alma? (entonces no va al descarte al salir de su espacio)</summary>
    internal bool ConsumeEventBecameSoul(CardData ev) => ev != null && _eventBecameSoul.Remove(ev);

    // ---------------------------------------------------------------- Headless Horseman

    private readonly Dictionary<CardData, int> _deathPreventedTurn = new Dictionary<CardData, int>();

    /// <summary>Headless Horseman: la primera vez que fuera a morir cada turno, previene la muerte, se cura en 2 y gana +1 al dado y -1 de ataque hasta el final del turno.
    /// El combate sigue (el monstruo no murió): el jugador activo debe seguir atacándolo.</summary>
    internal bool TryPreventMonsterDeath(MonsterSlot slot, CardData m)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || slot == null || m == null || !m.preventFirstDeathPerTurn) return false;
        if (_deathPreventedTurn.TryGetValue(m, out int t) && t == _turnSerial) return false;
        _deathPreventedTurn[m] = _turnSerial;
        LogGame($"{LogCard(m)} previene su muerte: se cura en 2, +1 al dado y -1 de ataque hasta el final del turno");
        m.health = 0;
        MonsterSelfHeal(slot, 2);
        ApplyTempDiceBuff(m, 1);
        if (m.attackDamage > 0) ApplyTemporaryAttackBuff(TargetSelection.ForMonster(m), -1);
        OnPassiveItemTriggered?.Invoke(GetCurrentPlayer(), m);
        return true;
    }

    // ---------------------------------------------------------------- Isaac!

    /// <summary>Isaac!: cada vez que recibe daño, el jugador activo elige a un jugador vivo y esto le causa 1 de daño.</summary>
    private void FireIsaacHit(CardData m)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || m == null) return;
        var active = GetCurrentPlayer();
        if (active == null) return;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = m, label = $"{m.cardName}: el jugador activo elige a quién causa 1 de daño" };
        link.resolve = () =>
        {
            var options = new List<PlayerData>();
            foreach (var p in PlayersInTurnOrder()) if (p != null && p.health > 0) options.Add(p);
            if (options.Count == 0) return true;
            BeginPlayerPick(active, options, i =>
            {
                var target = i >= 0 && i < options.Count ? options[i] : null;
                if (target == null) target = options.Contains(active) ? active : options[0]; // obligatorio: si no elige, se lo causa a sí mismo
                if (target.health <= 0) return;
                LogGame($"{LogCard(m)} causa 1 de daño a {LogName(target)}");
                ChangePlayerHealth(target, -1);
            });
            return true;
        };
        PushChainLink(link);
    }
}
