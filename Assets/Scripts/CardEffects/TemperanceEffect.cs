using UnityEngine;

/// <summary>Temperance: elige uno: recibe 1 de daño y gana 4¢, o recibe 2 de daño y gana 8¢.</summary>
[CreateAssetMenu(fileName = "TemperanceEffect", menuName = "Four Souls/Effects/Tarot - Temperance")]
public class TemperanceEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        gameManager.BeginTemperance(player, card);
    }

    public override string GetDescription() => "Elige: 1 de daño y 4¢, o 2 de daño y 8¢";
}
