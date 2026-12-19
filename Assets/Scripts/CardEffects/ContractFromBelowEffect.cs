using UnityEngine;

[CreateAssetMenu(fileName = "ContractFromBelowEffect", menuName = "Four Souls/Effects/Contract From Below")]
public class ContractFromBelowEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginContractFromBelow(player);
    }

    /// <summary>Solo si puede destruir 2 objetos propios y hay un objeto que robar.</summary>
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner) => gameManager == null || gameManager.CanUseContractFromBelow(owner);

    public override string GetDescription() => "Destruye 2 objetos que controles: roba un objeto no eterno de un jugador";
}
