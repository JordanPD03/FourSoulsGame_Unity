using UnityEngine;

/// <summary>Ehwaz: cada monstruo que no esté siendo atacado va al descarte y se repone con la cima del mazo de monstruos.</summary>
[CreateAssetMenu(fileName = "ReplaceAllMonstersEffect", menuName = "Four Souls/Effects/Replace All Monsters (Ehwaz)")]
public class ReplaceAllMonstersEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.ReplaceAllMonstersNotInCombat();
    }

    public override string GetDescription() => "Reemplaza cada monstruo que no esté siendo atacado";
}
