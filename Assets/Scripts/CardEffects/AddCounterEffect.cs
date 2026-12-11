using UnityEngine;

/// <summary>
/// Efecto que pone contadores sobre la carta que lo ejecuta (ej: The Bone, habilidad "poner 1 contador").
/// </summary>
[CreateAssetMenu(fileName = "AddCounterEffect", menuName = "Four Souls/Effects/Add Counter")]
public class AddCounterEffect : CardEffect
{
    [Header("Add Counter Settings")]
    [Tooltip("Cantidad de contadores a poner sobre la carta")]
    public int counterAmount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || card == null || gameManager == null)
        {
            Debug.LogWarning("AddCounterEffect: player, card o gameManager es null");
            return;
        }

        gameManager.AddCounters(player, card, counterAmount);
    }

    public override string GetDescription()
    {
        return $"Pon {counterAmount} contador(es)";
    }
}
