using UnityEngine;

/// <summary>Trinket (Curved Horn): +N de ataque (daño) solo para la tirada de ataque en curso.</summary>
[CreateAssetMenu(fileName = "AddAttackForRollEffect", menuName = "Four Souls/Effects/Add Attack For Roll")]
public class AddAttackForRollEffect : CardEffect
{
    [Tooltip("Ataque extra para esta tirada de ataque")]
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.AddAttackForCurrentRoll(amount, player);
    }

    public override string GetDescription() => $"+{amount} de ataque para esta tirada";
}
