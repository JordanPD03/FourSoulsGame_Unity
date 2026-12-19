using UnityEngine;

/// <summary>Host Hat: previene el próximo 1 de daño que fueras a recibir este turno; al prevenirlo, causa 1 de daño a otro jugador.</summary>
[CreateAssetMenu(fileName = "HostHatEffect", menuName = "Four Souls/Effects/Host Hat")]
public class HostHatEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.AddHostHatPrevention(player, card);
    }

    public override string GetDescription() => "Previene el próximo 1 de daño; al prevenirlo, 1 de daño a otro jugador";
}
