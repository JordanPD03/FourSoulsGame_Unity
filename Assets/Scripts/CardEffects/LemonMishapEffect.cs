using UnityEngine;

/// <summary>Lemon Mishap: hasta el final del turno, cada vez que un jugador realice una tirada de ataque de 1 o 2, causa 1 de daño a cada monstruo.</summary>
[CreateAssetMenu(fileName = "LemonMishapEffect", menuName = "Four Souls/Effects/Lemon Mishap")]
public class LemonMishapEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.ActivateLemonMishap(player, card);
    }

    public override string GetDescription() => "Hasta el final del turno: cada tirada de ataque de 1 o 2 causa 1 de daño a cada monstruo";
}
