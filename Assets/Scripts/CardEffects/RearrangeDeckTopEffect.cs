using UnityEngine;

/// <summary>
/// Sleight of Hand: el dueño elige un mazo (haciendo clic en él, como al elegir el objetivo de una bomba), mira las
/// 5 cartas de su cima y las vuelve a poner en el orden que quiera. La interacción corre en GameManager
/// (BeginDeckRearrange); la cadena de efectos espera a que termine.
/// </summary>
[CreateAssetMenu(fileName = "RearrangeDeckTopEffect", menuName = "Four Souls/Effects/Rearrange Deck Top")]
public class RearrangeDeckTopEffect : CardEffect
{
    [Tooltip("Cuántas cartas mira (0 = 5, Sleight of Hand). Ansuz: 4")]
    public int count = 0;

    public override bool RequiresTarget => true;

    public override TargetType[] AllowedTargets => new[] { TargetType.Deck };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null)
        {
            Debug.LogWarning("[RearrangeDeckTopEffect] player o gameManager es null");
            return;
        }
        if (target == null || target.targetType != TargetType.Deck)
        {
            Debug.LogWarning("[RearrangeDeckTopEffect] No se eligió un mazo.");
            return;
        }
        gameManager.BeginDeckRearrange(player, target.targetDeck, card, false, count);
    }

    public override string GetDescription()
    {
        return $"Mira las {(count > 0 ? count : 5)} cartas de la cima de un mazo y ponlas de vuelta en cualquier orden";
    }
}
