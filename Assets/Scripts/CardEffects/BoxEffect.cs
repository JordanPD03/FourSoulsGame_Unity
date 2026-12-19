using UnityEngine;

[CreateAssetMenu(fileName = "BoxEffect", menuName = "Four Souls/Effects/Box - Unlimited Loot")]
public class BoxEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.ActivateBox(player, card);
    }

    public override string GetDescription() => "Destruye esto. Si lo haces, puedes jugar cualquier cantidad de cartas de Loot hasta el final del turno";
}
