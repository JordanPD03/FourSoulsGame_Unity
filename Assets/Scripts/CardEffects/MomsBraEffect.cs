using UnityEngine;

/// <summary>Mom's Bra: elige un jugador o monstruo; la próxima instancia de daño que reciba se reduce a 1.</summary>
[CreateAssetMenu(fileName = "MomsBraEffect", menuName = "Four Souls/Effects/Mom's Bra")]
public class MomsBraEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player, TargetType.Monster };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.ApplyMomsBra(target);
    }

    public override string GetDescription() => "La próxima instancia de daño que reciba se reduce a 1";
}
