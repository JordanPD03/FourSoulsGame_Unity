using UnityEngine;

[CreateAssetMenu(fileName = "GiveThisToOtherPlayerEffect", menuName = "Four Souls/Effects/Give This To Another Player")]
public class GiveThisToOtherPlayerEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null || card == null) return;
        gameManager.GiveItemToOtherPlayer(player, card);
    }

    public override string GetDescription() => "Dale esto a otro jugador";
}
