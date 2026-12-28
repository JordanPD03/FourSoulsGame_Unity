using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Monstruos del lote S: Roundy, Monstro II, Mom's Heart! y Krampus.</summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- Daño de combate del monstruo (Roundy / Monstro II)

    /// <summary>El monstruo de combate le causó daño de combate al atacante.</summary>
    private void OnMonsterCombatDamageS(CardData m, MonsterSlot slot)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || m == null) return;
        if (m.combatDamageHitsOtherMonsters > 0) FireRoundy(m, m.combatDamageHitsOtherMonsters);
        if (m.combatDamageRollSideHit) FireMonstroII(m);
    }

    /// <summary>Roundy: 1 de daño a cada otro monstruo.</summary>
    private void FireRoundy(CardData m, int amount)
    {
        var active = GetCurrentPlayer();
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = m, label = $"{m.cardName}: {amount} de daño a cada otro monstruo" };
        link.resolve = () =>
        {
            if (MonsterSlotManager.Instance == null) return true;
            LogGame($"{LogCard(m)} causa {amount} de daño a cada otro monstruo");
            var targets = new List<MonsterSlot>();
            foreach (var s in MonsterSlotManager.Instance.GetAllSlots())
            {
                if (s == null || !s.HasMonster()) continue;
                var o = s.GetMonsterData();
                if (o == null || o == m || !IsMonsterLike(o) || IsMonsterDying(o)) continue;
                targets.Add(s);
            }
            foreach (var s in targets) MonsterSelfDamage(s, amount); // lo causa un monstruo, no el jugador activo
            return true;
        };
        PushChainLink(link);
    }

    /// <summary>Monstro II: el jugador activo tira; 1-3 → 1 de daño al jugador de su derecha (el siguiente); 4-6 → al de su izquierda (el anterior).</summary>
    private void FireMonstroII(CardData m)
    {
        var active = GetCurrentPlayer();
        if (active == null) return;
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = m, label = $"{m.cardName}: el jugador activo tira (1-3 derecha, 4-6 izquierda)" };
        link.resolve = () =>
        {
            RollDice(6, v =>
            {
                var target = SeatFromActive(v <= 3 ? 1 : -1); // derecha = siguiente en turno; izquierda = anterior
                if (target == null || target.health <= 0 || IsRoundOneDead(target)) return;
                LogGame($"{LogCard(m)} causa 1 de daño a {LogName(target)} ({v}: jugador de la {(v <= 3 ? "derecha" : "izquierda")})");
                ChangePlayerHealth(target, -1);
            }, active);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Mom's Heart!

    /// <summary>Mom's Heart!: quien gana esta alma elige al jugador con más almas (o uno de los empatados): ese jugador gana.</summary>
    private void FireMomsHeartWin(PlayerData gainer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || gainer == null) return;
        StartCoroutine(MomsHeartWinRoutine(gainer));
    }

    private IEnumerator MomsHeartWinRoutine(PlayerData gainer)
    {
        float end = GameClock.Now + 4f;
        while ((SoulFlightActive || _bonusSoulAwarding) && GameClock.Now < end) yield return null;
        yield return new WaitForSecondsRealtime(0.4f);
        if (_declaredWinnerId >= 0) yield break; // ya ganó alguien (p.ej. llegó a 4 almas con esta misma)
        int best = -1;
        foreach (var p in players) if (p != null && p.souls > best) best = p.souls;
        var tied = new List<PlayerData>();
        foreach (var p in players) if (p != null && p.souls == best) tied.Add(p);
        if (tied.Count == 0) yield break;
        if (tied.Count == 1)
        {
            LogGame($"{LogCardName("Mom's Heart!")}: {LogName(tied[0])} tiene más almas y gana");
            DeclareWinner(tied[0]);
            yield break;
        }
        BeginPlayerPick(gainer, tied, i =>
        {
            var w = i >= 0 && i < tied.Count ? tied[i] : (tied.Contains(gainer) ? gainer : tied[0]);
            LogGame($"{LogCardName("Mom's Heart!")}: {LogName(gainer)} elige a {LogName(w)}, que gana");
            DeclareWinner(w);
        });
    }

    // ---------------------------------------------------------------- Krampus

    /// <summary>Krampus: al inicio del turno, si está en juego, el jugador activo debe atacarlo una vez (la vena roja). Atacarlo una vez la quita, sin importar el resultado.</summary>
    private void ApplyKrampusDuty(PlayerData active)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || active == null || active.health <= 0 || _forcedAttackMonster != null || MonsterSlotManager.Instance == null) return;
        foreach (var s in MonsterSlotManager.Instance.GetAllSlots())
        {
            if (s == null || !s.HasMonster()) continue;
            var m = s.GetMonsterData();
            if (m == null || !m.mustBeAttackedEachTurn || !IsMonsterLike(m) || IsMonsterDying(m)) continue;
            SetForcedAttack(m);
            LogGame($"{LogName(active)} debe atacar a {LogCard(m)} este turno");
            return;
        }
    }

    // ---------------------------------------------------------------- Tumor

    /// <summary>Tumor: cada vez que recibe daño, causa N de daño a cada jugador no activo.</summary>
    private void FireTumor(CardData m, int amount)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || m == null || amount <= 0) return;
        var active = GetCurrentPlayer();
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = m, label = $"{m.cardName}: {amount} de daño a cada jugador no activo" };
        link.resolve = () =>
        {
            LogGame($"{LogCard(m)} causa {amount} de daño a cada jugador no activo");
            foreach (var p in PlayersInTurnOrder())
                if (p != null && p != GetCurrentPlayer() && p.health > 0 && !IsRoundOneDead(p)) ChangePlayerHealth(p, -amount);
            return true;
        };
        PushChainLink(link);
    }
}
