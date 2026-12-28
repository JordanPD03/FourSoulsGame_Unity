using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Habitaciones (lote 2): Bum-Bo Is Loose!, Bomb Bum, Blood Money, Blood Lust, Blind Rage, Blessing of the Inner Eye,
/// Blessing of Gluttony (ver ExtraLootStepDraws) y Butter Fingers. Blessing of Greed usa roomOnTurnStartEffects.
/// Toda la lógica corre en el servidor (u offline).
/// </summary>
public partial class GameManager
{
    internal const int ChoiceSetMonsterOrPlayer = 22; // Bomb Bum: monstruo (bits 0..15 = espacio) o jugador (bit 16 + playerId)

    private RoomPassive CurrentRoomPassive => currentRoom != null ? currentRoom.roomPassive : RoomPassive.None;

    private int _attacksDeclaredThisTurn;     // ataques declarados por el jugador activo en este turno
    private bool _innerEyeDone;               // Inner Eye ya se ofreció para la declaración de ataque en curso
    private CardData _roomDutyRoom;           // habitación cuya "vena" (ataque obligatorio) se aplicó este turno

    // ---------------------------------------------------------------- Ataques obligatorios (la vena): Blood Lust / Blind Rage

    /// <summary>Inicio de turno (tras reiniciar los ataques): limpia el estado y aplica la vena de la habitación.</summary>
    private void ResetRoomAttackStateForTurn(PlayerData active)
    {
        _attacksDeclaredThisTurn = 0;
        _innerEyeDone = false;
        _roomDutyRoom = null;
        ApplyRoomAttackDuty(active);
        ApplyCurseAttackDuty(active); // Curse of Blood Lust
        ApplyKrampusDuty(active); // Krampus: la vena roja sobre él
        _meekGranted = false;
        ApplyMeekExtraAttack(active); // Might for the Meek
    }

    /// <summary>"El jugador activo debe atacar (al mazo) una vez cada turno si es capaz": la vena, sin ataques extra (usa el normal).</summary>
    private void ApplyRoomAttackDuty(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || p != GetCurrentPlayer() || currentRoom == null) return;
        if (_attacksDeclaredThisTurn > 0 || _roomDutyRoom == currentRoom) return; // ya atacó este turno, o ya se aplicó
        var rp = currentRoom.roomPassive;
        if (rp == RoomPassive.MustAttackBloodLust) p.mustAttackAny++;
        else if (rp == RoomPassive.MustAttackDeck) p.mustAttackDeck++;
        else return;
        _roomDutyRoom = currentRoom;
        OnPlayerLootStateChanged?.Invoke(p);
        RefreshExtraAttackBadge(p);
    }

    /// <summary>La habitación se va sin que se haya cumplido su vena: ya no obliga.</summary>
    private void RemoveRoomAttackDuty(CardData oldRoom)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || oldRoom == null || _roomDutyRoom != oldRoom) return;
        var p = GetCurrentPlayer();
        _roomDutyRoom = null;
        if (p == null) return;
        if (oldRoom.roomPassive == RoomPassive.MustAttackBloodLust && p.mustAttackAny > 0) p.mustAttackAny--;
        else if (oldRoom.roomPassive == RoomPassive.MustAttackDeck && p.mustAttackDeck > 0) p.mustAttackDeck--;
        else return;
        OnPlayerLootStateChanged?.Invoke(p);
        RefreshExtraAttackBadge(p);
    }

    /// <summary>Se gastó un ataque (declaración). Blood Lust: la primera vez del turno, debe atacar una vez adicional.</summary>
    private void OnAttackDeclaredForRooms(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || p != GetCurrentPlayer()) return;
        _attacksDeclaredThisTurn++;
        _innerEyeDone = false; // el próximo ataque que declare vuelve a activar Inner Eye
        if (_attacksDeclaredThisTurn == 1 && CurrentRoomPassive == RoomPassive.MustAttackBloodLust)
        {
            GrantExtraAttack(p, 1, false, true);
            ShowLocalHint("Blood Lust: debes atacar una vez adicional este turno");
        }
    }

    /// <summary>Blind Rage: si atacar algo que no es el mazo le dejaría sin ataques para el mazo, no se puede.</summary>
    private bool BlindRageBlocksOtherAttack(PlayerData p)
    {
        if (p == null || CurrentRoomPassive != RoomPassive.MustAttackDeck || p.mustAttackDeck <= 0) return false;
        if (GetRemainingAttacks(p) - 1 >= p.mustAttackDeck) return false;
        DenyHint("Blind Rage: primero debes atacar el mazo de monstruos", p);
        return true;
    }

    // ---------------------------------------------------------------- Blessing of the Inner Eye

    /// <summary>
    /// Al declarar un ataque (a lo que sea), antes de fijar el objetivo: puede mirar las 3 primeras del mazo de monstruos y ordenarlas.
    /// Devuelve true si se abrió el panel: ese intento NO cuenta como ataque; se ataca al volver a elegir un objetivo.
    /// </summary>
    private bool TryInnerEyeBeforeAttack(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null || _innerEyeDone) return false;
        if (CurrentRoomPassive != RoomPassive.PeekMonsterDeckOnAttack || p != GetCurrentPlayer()) return false;
        if (GetRemainingAttacks(p) <= 0 || _deckRearrange != null || GetDeck(DeckType.Monster).Count == 0) return false;
        _innerEyeDone = true;
        BeginDeckRearrange(p, DeckType.Monster, currentRoom, false, 3);
        ShowLocalHint("Blessing of the Inner Eye: ordena el mazo y vuelve a elegir qué atacar");
        return true;
    }

    // ---------------------------------------------------------------- Fin de turno: Bum-Bo Is Loose! / Butter Fingers

    /// <summary>Apila el efecto de fin de turno de la habitación. Devuelve true si apiló algo (el turno espera a que se resuelva).</summary>
    private bool FireRoomEndOfTurnLinks(PlayerData ending)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || ending == null || currentRoom == null) return false;
        var room = currentRoom;
        if (room.roomPassive == RoomPassive.EndTurnLose2Coins)
        {
            if (ending.coins <= 0) return false;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = ending, card = room, label = $"{room.cardName}: pierde 2¢" };
            link.resolve = () => { int n = Mathf.Min(2, ending.coins); if (n > 0) ChangePlayerCoins(ending, -n); return true; };
            PushChainLink(link);
            return true;
        }
        if (room.roomPassive == RoomPassive.GreedLooms)
        {
            if (_purchasesThisTurn > 0 || ending.hand.Count == 0) return false;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = ending, card = room, label = $"{room.cardName}: no compró, descarta su mano" };
            link.resolve = () => { if (_purchasesThisTurn == 0 && ending.hand.Count > 0) DiscardHandAndLootAll(0, ending); return true; };
            PushChainLink(link);
            return true;
        }
        if (room.roomPassive == RoomPassive.SpiderWebs)
        {
            if (!ending.characterAbilityReady) return false;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = ending, card = room, label = $"{room.cardName}: desactiva su personaje" };
            link.resolve = () => { if (ending.characterAbilityReady) { ending.characterAbilityReady = false; OnPlayerLootStateChanged?.Invoke(ending); } return true; };
            PushChainLink(link);
            return true;
        }
        if (room.roomPassive == RoomPassive.RedVise)
        {
            if (ending.health <= 0 || LootInHand(ending).Count > 1) return false;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = ending, card = room, label = $"{room.cardName}: 1 o menos cartas de Loot, recibe 1 de daño" };
            link.resolve = () => { if (ending.health > 0 && LootInHand(ending).Count <= 1) ChangePlayerHealth(ending, -1); return true; };
            PushChainLink(link);
            return true;
        }
        if (room.roomPassive == RoomPassive.EndTurnDiscardLoot)
        {
            if (LootInHand(ending).Count == 0) return false;
            var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = ending, card = room, label = $"{room.cardName}: descarta una carta de Loot" };
            link.resolve = () => { StartCoroutine(Busy(DiscardOneChosenLootRoutine(ending))); return true; };
            PushChainLink(link);
            return true;
        }
        return false;
    }

    /// <summary>'player' elige en su abanico UNA carta de Loot y la descarta (sin elegir a tiempo, la última).</summary>
    private IEnumerator DiscardOneChosenLootRoutine(PlayerData player)
    {
        var loot = LootInHand(player);
        if (loot.Count == 0) yield break;
        CardData pick = null;
        if (loot.Count == 1) pick = loot[0];
        else yield return StartCoroutine(PickHandCardRoutine(player, 2, c => pick = c));
        if (pick == null || !player.hand.Contains(pick)) { loot = LootInHand(player); if (loot.Count == 0) yield break; pick = loot[loot.Count - 1]; }
        DiscardChosenLootWithVisuals(player, pick);
        yield return new WaitForSeconds(slideDuration + 0.3f);
    }

    /// <summary>Descarta 'pick' de la mano con su vuelo al descarte (local y en los demás clientes, igual que la pena de muerte).</summary>
    private void DiscardChosenLootWithVisuals(PlayerData player, CardData pick)
    {
        Vector3? startPos = TryGetPlayerHandWorldPosition(player);
        int handIndex = player.hand.IndexOf(pick);
        DiscardCard(player, pick);
        OnDeathPenaltyLootDiscarded?.Invoke(player, pick, handIndex);
        if (!IsLocalPlayer(player))
        {
            if (startPos.HasValue) AnimateItemToDiscard(pick, player, startPos.Value, 0.2f);
            else ResumeDiscardVisuals(pick.cardType, refreshNow: true);
        }
    }

    // ---------------------------------------------------------------- Blood Money

    private void FireBloodMoney(PlayerData dead)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || dead == null || CurrentRoomPassive != RoomPassive.DeathOthersGain4) return;
        var room = currentRoom;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = GetCurrentPlayer() ?? dead, card = room, label = $"{room.cardName}: cada otro jugador gana 4¢" };
        link.resolve = () =>
        {
            foreach (var o in PlayersInTurnOrder()) if (o != null && o != dead) ChangePlayerCoins(o, 4);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Bomb Bum

    /// <summary>Descartar Loot como costo de una habilidad de la habitación: elige la carta en el abanico, la descarta y apila la habilidad.</summary>
    private IEnumerator RoomDiscardCostRoutine(PlayerData p, CardData room, int abilityIndex)
    {
        var loot = LootInHand(p);
        if (loot.Count == 0) yield break;
        CardData pick = null;
        if (loot.Count == 1) pick = loot[0];
        else yield return StartCoroutine(PickHandCardRoutine(p, 2, c => pick = c));
        if (pick == null || !p.hand.Contains(pick)) yield break; // sin elegir: no se usa la habilidad
        if (room != currentRoom) yield break;
        DiscardChosenLootWithVisuals(p, pick);
        yield return new WaitForSeconds(slideDuration + 0.3f);
        if (room != currentRoom) yield break;
        PushRoomAbilityLink(p, room, abilityIndex, pick);
    }

    private static bool IsBombCard(CardData c) => c != null && !string.IsNullOrEmpty(c.cardName) && c.cardName.IndexOf("bomb", StringComparison.OrdinalIgnoreCase) >= 0; // A Bomb, Gold Bomb...

    /// <summary>Bomb Bum: tira (3 veces si la carta descartada era una bomba). 1-4: 1 de daño a un monstruo o jugador; 5-6: recibe 1 de daño.</summary>
    internal void BeginBombBum(PlayerData p, CardData discarded)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || p == null) return;
        int rolls = IsBombCard(discarded) ? 3 : 1;
        Debug.Log($"[Rooms][DIAG] Bomb Bum: {p.playerName} descartó {(discarded != null ? discarded.cardName : "?")} -> {rolls} tirada(s)");
        BombBumRoll(p, rolls);
    }

    private void BombBumRoll(PlayerData p, int left)
    {
        if (left <= 0 || p == null) return;
        RollDice(6, v =>
        {
            Action next = () => { if (left > 1) BombBumRoll(p, left - 1); };
            if (v <= 4) DamageMonsterOrPlayerChoice(p, 1, next);
            else { ChangePlayerHealth(p, -1); next(); }
        }, p);
    }

    /// <summary>'source' elige en el tablero un monstruo o un jugador (vivo) y le causa 'amount' de daño. Sin elegir a tiempo, al azar.</summary>
    internal void DamageMonsterOrPlayerChoice(PlayerData source, int amount, Action done = null, int setId = ChoiceSetMonsterOrPlayer)
    {
        if (source == null || NetworkPrototypeHelper.IsRemoteClient) { done?.Invoke(); return; }
        var valid = new List<int>();
        var slots = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        if (slots != null)
            for (int i = 0; i < slots.Count && i < 16; i++)
            {
                var s = slots[i];
                if (s == null || !s.HasMonster()) continue;
                var m = s.GetMonsterData();
                if (IsMonsterLike(m) && !IsMonsterDying(m)) valid.Add(i);
            }
        if (players != null)
            foreach (var pl in players) if (pl != null && pl.health > 0 && pl.playerId >= 0 && pl.playerId < 15) valid.Add(16 + pl.playerId);
        if (valid.Count == 0) { done?.Invoke(); return; }
        Action<int> hit = idx =>
        {
            if (idx < 16)
            {
                var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                if (all != null && idx >= 0 && idx < all.Count && all[idx] != null && all[idx].HasMonster())
                {
                    var slot = all[idx];
                    if (!slot.GetMonsterData().damageShield) slot.PlayTakeDamageAnimation();
                    MonsterSlotManager.Instance.DamageMonster(slot, amount);
                }
            }
            else
            {
                var target = players.Find(pl => pl != null && pl.playerId == idx - 16);
                if (target != null && target.health > 0) ChangePlayerHealth(target, -amount);
            }
            done?.Invoke();
        };
        if (valid.Count == 1) { hit(valid[0]); return; }
        int mask = 0;
        foreach (var v in valid) mask |= 1 << v;
        BeginChoice(source, setId, mask, idx => hit(valid.Contains(idx) ? idx : valid[UnityEngine.Random.Range(0, valid.Count)]));
    }
}
