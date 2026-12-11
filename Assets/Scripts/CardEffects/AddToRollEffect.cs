using UnityEngine;

/// <summary>Suma (o resta, con delta negativo) a la tirada en curso (ej: The Bone +1).</summary>
[CreateAssetMenu(fileName = "AddToRollEffect", menuName = "Four Souls/Effects/Add To Roll")]
public class AddToRollEffect : RollModifierEffect
{
    [Header("Add To Roll Settings")]
    [Tooltip("Cantidad a sumar a la tirada (negativa para restar)")]
    public int delta = 1;

    protected override void ApplyToRoll(GameManager gameManager)
    {
        gameManager.ModifyCurrentRoll(delta);
    }

    public override string GetDescription() => delta >= 0 ? $"+{delta} a la tirada" : $"{delta} a la tirada";
}
