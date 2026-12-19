using UnityEngine;

/// <summary>Death: mata a un jugador.</summary>
[CreateAssetMenu(fileName = "KillPlayerEffect", menuName = "Four Souls/Effects/Tarot - Kill Player")]
public class KillPlayerEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || target == null || target.targetPlayer == null) return;
        gameManager.KillPlayer(target.targetPlayer);
    }

    public override string GetDescription() => "Mata a un jugador";
}
