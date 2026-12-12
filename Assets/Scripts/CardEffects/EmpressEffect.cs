using UnityEngine;

/// <summary>The Empress: elige un jugador; gana +1 de ataque y +1 a las tiradas de dado hasta el final del turno.</summary>
[CreateAssetMenu(fileName = "EmpressEffect", menuName = "Four Souls/Effects/The Empress")]
public class EmpressEffect : CardEffect
{
    public int attackAmount = 1;
    public int rollAmount = 1;

    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || target == null || target.targetPlayer == null) return;
        gameManager.ApplyTemporaryAttackBuff(target, attackAmount);
        gameManager.AddTempRollBonus(target.targetPlayer, rollAmount, card);
        // Jugada como respuesta a la tirada del objetivo: esa misma tirada también recibe el +1 (el +1 de ataque ya cuenta para su daño)
        gameManager.ModifyCurrentRollOf(target.targetPlayer, rollAmount);
    }

    public override string GetDescription() => $"Un jugador gana +{attackAmount} de ataque y +{rollAmount} a las tiradas hasta el final del turno";
}
