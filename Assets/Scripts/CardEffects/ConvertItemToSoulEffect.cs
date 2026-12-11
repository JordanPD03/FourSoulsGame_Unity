using UnityEngine;

/// <summary>
/// Convierte la carta que lo ejecuta en un alma, perdiendo todas sus habilidades (ej: The Bone,
/// habilidad "gasta 5 contadores: conviértete en un alma"). La carta ya está en activeItems del
/// jugador, así que solo se muta (ver GameManager.ConvertItemToSoul) en vez de agregarse de nuevo.
/// </summary>
[CreateAssetMenu(fileName = "ConvertItemToSoulEffect", menuName = "Four Souls/Effects/Convert Item To Soul")]
public class ConvertItemToSoulEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || card == null || gameManager == null)
        {
            Debug.LogWarning("ConvertItemToSoulEffect: player, card o gameManager es null");
            return;
        }

        gameManager.ConvertItemToSoul(player, card);
    }

    public override string GetDescription()
    {
        return "Conviértete en un alma";
    }
}
