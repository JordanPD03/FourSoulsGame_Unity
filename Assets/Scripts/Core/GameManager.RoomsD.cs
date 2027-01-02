using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Habitaciones que pueden ser atacadas (Gus). La habitación vive como monstruo en el espacio de habitación de
/// MonsterSlotManager (RoomSlot, siempre el último de GetAllSlots). Toda la lógica corre en el servidor (u offline).
/// </summary>
public partial class GameManager
{
    // Jugadores no activos que se unieron al ataque contra Gus (tiraron 4-6 al declararse el ataque)
    private readonly List<PlayerData> _gusHelpers = new List<PlayerData>();
    // +ataque de la tirada en curso de cada unido (Curved Horn del unido: no va al activo)
    private readonly Dictionary<PlayerData, int> _gusHelperAttackBonus = new Dictionary<PlayerData, int>();
    // Gus murió: su carta sigue en el espacio hasta que termine el combate y la cadena (luego se revela otra habitación)
    private CardData _roomMonsterDying;

    private bool IsRoomMonsterDying(CardData m) => m != null && m == _roomMonsterDying;

    /// <summary>Monstruo, jefe o habitación atacable (Gus): lo que los efectos "elige un monstruo" pueden apuntar.</summary>
    internal static bool IsMonsterLike(CardData m) =>
        m != null && (m.cardType == CardType.Monster || m.cardType == CardType.Boss || MonsterSlotManager.IsAttackableRoom(m));

    private void ClearGusCombatState()
    {
        _gusHelpers.Clear();
        _siblingCombat = false;
        ClearSiblingAttacking(); // Sibling Rivalry: fin del ataque (o se canceló)
        foreach (var kv in _gusHelperAttackBonus) ClearGusHelperBonus(kv.Key, kv.Value);
        _gusHelperAttackBonus.Clear();
    }

    /// <summary>Un unido murió: ya no ataca a Gus.</summary>
    private void OnGusHelperDied(PlayerData p)
    {
        if (p == null || !_gusHelpers.Remove(p)) return;
        if (p.siblingAttacking) { p.siblingAttacking = false; OnPlayerLootStateChanged?.Invoke(p); }
        if (_gusHelperAttackBonus.TryGetValue(p, out var b)) { ClearGusHelperBonus(p, b); _gusHelperAttackBonus.Remove(p); }
    }

    private void ClearGusHelperBonus(PlayerData p, int amount)
    {
        if (p == null || amount == 0) return;
        p.tempAttackBonus -= amount;
        OnPlayerLootStateChanged?.Invoke(p);
    }

    /// <summary>Curved Horn de un unido: +N de ataque solo para SU tirada de ataque en curso. Devuelve false si 'owner' no es un unido.</summary>
    private bool TryAddGusHelperAttack(PlayerData owner, int amount)
    {
        if (owner == null || !isInCombat || owner == combatPlayer || !_gusHelpers.Contains(owner)) return false;
        _gusHelperAttackBonus.TryGetValue(owner, out var cur);
        _gusHelperAttackBonus[owner] = cur + amount;
        owner.tempAttackBonus += amount; // indicador (espada roja +X)
        OnPlayerLootStateChanged?.Invoke(owner);
        return true;
    }

    // ---------------------------------------------------------------- Declarar un ataque sobre Gus

    /// <summary>BeginCombat: "cuando un ataque es declarado sobre esto, cada jugador no-activo tira; 4-6: se une".</summary>
    private void OnAttackDeclaredOnRoomMonster(PlayerData active, MonsterSlot slot)
    {
        ClearGusCombatState();
        if (NetworkPrototypeHelper.IsRemoteClient || slot == null || !slot.IsRoomSlot || currentRoom == null || currentRoom.roomPassive != RoomPassive.Gus) return;
        var others = new List<PlayerData>();
        foreach (var p in PlayersInTurnOrder()) if (p != null && p != active && p.health > 0) others.Add(p);
        if (others.Count == 0) return;
        var room = currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = room, label = $"{room.cardName}: cada jugador no activo tira (4-6: se une al ataque)" };
        link.resolve = () => { StartCoroutine(Busy(GusRecruitRoutine(others))); return true; };
        PushChainLink(link);
    }

    /// <summary>Cada no activo tira, uno tras otro (en orden de turno); todas las tiradas entran a la cadena juntas (Busy la retiene).</summary>
    private IEnumerator GusRecruitRoutine(List<PlayerData> others)
    {
        foreach (var p in others)
        {
            if (p == null || p.health <= 0) continue;
            var who = p;
            RollDice(6, v => { if (v >= 4 && who.health > 0 && !_gusHelpers.Contains(who)) _gusHelpers.Add(who); }, who);
            yield return null;
            while (_rollsInFlight > 0) yield return null; // que termine su animación (y entre su eslabón) antes de la siguiente
        }
    }

    // ---------------------------------------------------------------- Tiradas de ataque

    /// <summary>¿El combate actual es contra Gus con jugadores unidos?</summary>
    private bool GusHasHelpers()
    {
        if (!isInCombat || combatSlot == null || (!combatSlot.IsRoomSlot && !_siblingCombat)) return false; // Sibling Rivalry: contra cualquier monstruo
        foreach (var h in _gusHelpers) if (h != null && h.health > 0) return true;
        return false;
    }

    /// <summary>Unidos vivos, en orden de turno.</summary>
    private List<PlayerData> GusHelpersInOrder()
    {
        var list = new List<PlayerData>();
        foreach (var p in PlayersInTurnOrder()) if (p != null && p.health > 0 && _gusHelpers.Contains(p)) list.Add(p);
        return list;
    }

    /// <summary>Tirada de ataque del activo y, enseguida, la de cada unido en orden de turno. Todas entran a la cadena a la vez.</summary>
    private IEnumerator GusAttackRollsRoutine(System.Action<int> onActiveResult)
    {
        var gus = combatSlot != null ? combatSlot.CurrentMonster : null;
        _nextRollIsAttack = true;
        RollDice(6, onActiveResult, combatPlayer);
        yield return null;
        while (_rollsInFlight > 0) yield return null;
        foreach (var h in GusHelpersInOrder())
        {
            if (!isInCombat) yield break;
            var who = h;
            _nextRollIsAttack = true;
            RollDice(6, v => ApplyGusHelperRoll(who, v, gus), who); // su resultado se aplica al resolverse SU tirada
            yield return null;
            while (_rollsInFlight > 0) yield return null;
        }
    }

    /// <summary>
    /// Se resolvió la tirada de ataque de un unido: acierta → daña a Gus con su ataque; falla → recibe el daño de Gus.
    /// No hace nada si el combate terminó, Gus ya murió, el activo murió o el unido murió.
    /// </summary>
    private void ApplyGusHelperRoll(PlayerData h, int v, CardData gus)
    {
        int bonus = 0;
        if (h != null && _gusHelperAttackBonus.TryGetValue(h, out bonus)) { _gusHelperAttackBonus.Remove(h); ClearGusHelperBonus(h, bonus); }
        if (NetworkPrototypeHelper.IsRemoteClient || h == null || gus == null || h.health <= 0 || !_gusHelpers.Contains(h)) return;
        if (!isInCombat || combatSlot == null || !combatSlot.HasMonster() || combatSlot.CurrentMonster != gus || IsMonsterDying(gus)) return;
        if (combatPlayer == null || combatPlayer.health <= 0) return;
        if (v >= Mathf.Min(6, gus.diceRequirement + MonsterDiceBonusFor(gus))) // requisito máximo 6
        {
            int dmg = h.attackDamage + bonus;
            if (dmg <= 0) return;
            var ownedBeforeHit = ItemsSnapshot(h);
            int splashN = OtherMonstersSplashCount(h, v, out var splashSrc); // contados antes del golpe (no los de la recompensa)
            var hitSlot = combatSlot;
            MonsterDamageSourceOverride = h; // Splash Damage: el daño lo causa el unido
            try { MonsterSlotManager.Instance.DamageMonster(combatSlot, dmg); } // el alma igual la gana el activo (DamageMonster → DefeatMonster con el activo)
            finally { MonsterDamageSourceOverride = null; }
            // Sibling Rivalry: si este golpe lo mató, el unido también gana las recompensas
            if (_siblingCombat && hitSlot != null && (!hitSlot.HasMonster() || hitSlot.CurrentMonster != gus || IsMonsterDying(gus))) GrantSiblingRewards(h, gus, hitSlot);
            FireCombatDamageTrigger(h, ownedBeforeHit); // Brimstone del unido
            FireMomsKnife(h, gus, v, splashN, splashSrc); // Mom's Knife del unido
        }
        else
        {
            FireTrigger(TriggerEvent.OnAttackMiss, h); // Tape Worm del unido
            int atk = InfamyBlocks(h, v) ? 0 : MonsterAttack(gus); // Infamy del unido
            if (atk > 0) StartCoroutine(Busy(GusHelperMissRoutine(h, atk)));
        }
    }

    private IEnumerator GusHelperMissRoutine(PlayerData h, int atk)
    {
        if (combatSlot != null) combatSlot.PlayAttackAnimation();
        yield return new WaitForSeconds(0.3f);
        if (h != null && h.health > 0) ChangePlayerHealth(h, -atk); // si muere, paga sus penalizaciones fuera del combate (ChangePlayerHealth) y deja de atacar
        yield return new WaitForSeconds(0.3f);
    }

    // ---------------------------------------------------------------- Muerte de Gus

    /// <summary>MonsterSlotManager.DefeatMonster (espacio de habitación): alma al activo, +1 tesoro a cada jugador; luego se revela otra habitación.</summary>
    internal void DefeatRoomMonster(MonsterSlot slot, PlayerData rewardPlayer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || slot == null) return;
        var gus = slot.GetMonsterData();
        if (gus == null || IsRoomMonsterDying(gus)) return;
        _roomMonsterDying = gus;
        if (rewardPlayer == null) rewardPlayer = GetCurrentPlayer();
        int souls = Mathf.Max(gus.rewardSoulsMin, gus.rewardSoulsMax);
        if (rewardPlayer != null && souls > 0) AddSouls(rewardPlayer, souls, gus);
        foreach (var p in PlayersInTurnOrder()) if (p != null) GrantTreasuresStaggered(p, 1); // "cada jugador gana +1 tesoro"
        OnAnyMonsterDied(gus);
        FireMonsterDiedTriggers(); // The Midas Touch (sin preguntar por cambiar de habitación: la habitación murió)
        StartCoroutine(RoomMonsterKilledRoutine(slot, gus));
    }

    private IEnumerator RoomMonsterKilledRoutine(MonsterSlot slot, CardData gus)
    {
        float waited = 0f;
        while (isInCombat && combatSlot == slot && waited < 15f) { waited += GameClock.DeltaTime; yield return null; } // que el combate lo vea muerto y termine
        RunWhenChainIdle(() =>
        {
            if (currentRoom == gus)
            {
                // Ya es un alma: no va al descarte de habitaciones
                currentRoom = null;
                OnRoomChanged?.Invoke(gus, null, false);
                RemoveRoomAttackDuty(gus);
            }
            if (_roomMonsterDying == gus) _roomMonsterDying = null;
            RevealNextRoom();
        });
    }
}
