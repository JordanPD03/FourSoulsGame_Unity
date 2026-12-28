using UnityEngine;

/// <summary>Pills!: los monstruos que ataques tienen +N/-N al dado hasta el final del turno.</summary>
[CreateAssetMenu(fileName = "AttackedMonsterDiceEffect", menuName = "Four Souls/Effects/Attacked Monsters Dice Mod")]
public class AttackedMonsterDiceEffect : CardEffect
{
    public int delta = -1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        gameManager.AddAttackedMonsterDice(player, delta);
    }

    public override string GetDescription() => $"Los monstruos que ataques tienen {(delta >= 0 ? "+" : "")}{delta} al dado hasta el final del turno";
}
