using UnityEngine;

/// <summary>Vuelve a tirar la tirada en curso (ej: D6).</summary>
[CreateAssetMenu(fileName = "RerollDiceEffect", menuName = "Four Souls/Effects/Reroll Dice")]
public class RerollDiceEffect : RollModifierEffect
{
    protected override void ApplyToRoll(GameManager gameManager)
    {
        gameManager.RerollCurrentRoll();
    }

    public override string GetDescription() => "Vuelve a tirar el dado";
}
