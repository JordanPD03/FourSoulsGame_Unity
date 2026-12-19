using UnityEngine;

/// <summary>The Lovers / The Chariot / Strength: el jugador elegido gana +ataque y/o +vida hasta el final del turno, y ataques adicionales este turno.</summary>
[CreateAssetMenu(fileName = "BuffPlayerEffect", menuName = "Four Souls/Effects/Tarot - Buff Player")]
public class BuffPlayerEffect : CardEffect
{
    public int attack = 0;
    public int health = 0;
    public int extraAttacks = 0;

    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        var who = target != null && target.targetPlayer != null ? target.targetPlayer : player;
        gameManager.ApplyTarotBuff(who, attack, health, extraAttacks);
    }

    public override string GetDescription() => $"Un jugador gana +{attack} de ataque y +{health} de vida hasta el final del turno";
}
