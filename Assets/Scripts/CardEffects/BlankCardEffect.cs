using UnityEngine;

[CreateAssetMenu(fileName = "BlankCardEffect", menuName = "Four Souls/Effects/Blank Card - Copy Next Loot")]
public class BlankCardEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.ActivateBlankCard(player);
    }

    public override string GetDescription() => "La próxima vez que juegues una carta de Loot (no trinket) este turno, cópiala";
}
