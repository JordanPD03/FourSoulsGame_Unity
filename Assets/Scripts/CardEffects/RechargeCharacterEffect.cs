using UnityEngine;

[CreateAssetMenu(fileName = "RechargeCharacterEffect", menuName = "Four Souls/Effects/Recharge Your Character")]
public class RechargeCharacterEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.RechargeCharacter(player);
    }

    /// <summary>Solo entra en la cadena si el personaje está gastado (si no, recargarlo no hace nada).</summary>
    public override bool CanTrigger(GameManager gameManager, PlayerData owner) => owner == null || !owner.characterAbilityReady;

    public override string GetDescription() => "Recarga tu personaje";
}
