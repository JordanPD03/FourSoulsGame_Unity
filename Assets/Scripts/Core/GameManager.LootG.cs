using System;
using UnityEngine;

/// <summary>Loot del lote G: Charged Penny, Cancer, Bomb!, A Sack, Jera, Holy Card, Credit Card (más copias de A Penny! y 4 Cents!).</summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- Jera

    /// <summary>Cartas de Loot en la mano de 'p' (Jera: "lootea X").</summary>
    internal int LootCardsInHand(PlayerData p) => LootInHand(p).Count;

    // ---------------------------------------------------------------- Holy Card

    /// <summary>Holy Card: la próxima vez que 'p' fuera a morir este turno, se previene la muerte.</summary>
    internal void GrantHolyCard(PlayerData p)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        p.holyCardShield = true;
        OnPlayerLootStateChanged?.Invoke(p); // bufo en su tablero (y se replica)
        Chain.AddResolutionDelay(1.2f); // que se vea aparecer el escudo antes de que resuelva lo siguiente (p.ej. el daño de Mulliboom que lo gasta)
    }

    /// <summary>
    /// Daño que mataría a 'player' con Holy Card activa: se gasta, el daño se reduce para que quede con 1♥ y, si es su turno,
    /// se cancela todo lo que no se resolvió y el turno termina. Devuelve el daño final (negativo) a aplicar.
    /// </summary>
    private int ApplyHolyCard(PlayerData player, int amount)
    {
        if (player == null || !player.holyCardShield || amount >= 0 || player.health + amount > 0 || NetworkPrototypeHelper.IsRemoteClient) return amount;
        player.holyCardShield = false;
        OnPlayerLootStateChanged?.Invoke(player);
        Debug.Log($"[Holy Card] Se previene la muerte de {player.playerName}");
        LogPrevention($"se previene la muerte de {LogName(player)} (queda con 1 de vida)");
        int final = -(player.health - 1); // queda con 1 de vida
        CancelEverythingAndEndTurn(player); // solo hace algo si es su turno
        return final;
    }

    // ---------------------------------------------------------------- Credit Card

    private bool _creditCardActive; // campo (no propiedad) para que viaje en los guardados
    public bool CreditCardActive => _creditCardActive;
    /// <summary>Servidor: Credit Card se activó / se gastó (el bridge lo replica para que los precios se vean bien).</summary>
    public event Action<bool> OnCreditCardChanged;

    internal void SetCreditCard(bool on)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || _creditCardActive == on) return;
        _creditCardActive = on;
        OnCreditCardChanged?.Invoke(on);
    }

    internal void Network_MirrorCreditCard(bool on) { _creditCardActive = on; }
}

/// <summary>Loot del lote G2: Pills! (dado de los monstruos que ataques), Pink Eye, Joker.</summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- Pills!: "los monstruos que ataques tienen ±N🎲 hasta el final del turno"

    internal void AddAttackedMonsterDice(PlayerData p, int delta)
    {
        if (p == null || delta == 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        p.attackedMonsterDiceMod = Mathf.Clamp(p.attackedMonsterDiceMod + delta, -7, 7);
        OnPlayerLootStateChanged?.Invoke(p); // se replica; los dados de los monstruos se redibujan solos
    }

    // ---------------------------------------------------------------- Pink Eye

    /// <summary>'victim' recibió daño de combate con una tirada de ataque de 1: sus Pink Eye causan daño a quien se lo causó (monstruo o jugador).</summary>
    private void FireHurtOnAttackRoll1(PlayerData victim, CardData monster, PlayerData sourcePlayer)
    {
        if (victim == null || NetworkPrototypeHelper.IsRemoteClient) return;
        FireTrigger(TriggerEvent.OnHurtOnAttackRoll1, victim, new TriggerContext { amount = 1, isAttackRoll = true, attackTarget = monster, roller = sourcePlayer });
    }

    internal void DamageCombatSource(PlayerData source, CardData monster, PlayerData sourcePlayer, int amount)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || amount <= 0) return;
        if (monster != null)
        {
            var mgr = MonsterSlotManager.Instance;
            if (mgr == null) return;
            foreach (var s in mgr.GetAllSlots())
            {
                if (s == null || s.CurrentMonster != monster || IsMonsterDying(monster)) continue;
                MonsterDamageSourceOverride = source;
                try { mgr.DamageMonster(s, amount); }
                finally { MonsterDamageSourceOverride = null; }
                return;
            }
            return;
        }
        if (sourcePlayer != null && sourcePlayer.health > 0) ChangePlayerHealth(sourcePlayer, -amount);
    }

    // ---------------------------------------------------------------- Joker (reutiliza el panel de Dead Bird)

    internal const int HandStealJoker = 100; // se suma al índice del dueño de la mano: cambia solo el título del panel
}
