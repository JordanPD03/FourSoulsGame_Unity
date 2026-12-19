using UnityEngine;

/// <summary>Glass Cannon: destruye otro objeto, luego tira: 1-5 destruye esto y lootea 2; 6 recarga esto.</summary>
[CreateAssetMenu(fileName = "GlassCannonEffect", menuName = "Four Souls/Effects/Glass Cannon")]
public class GlassCannonEffect : CardEffect
{
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        foreach (var kv in gameManager.OtherItemOptions(null))
            if (!UsesThis(kv.Value)) return true; // hay OTRO objeto (no un Glass Cannon) que destruir
        return false;
    }

    private bool UsesThis(CardData c)
    {
        if (c == null || c.abilities == null) return false;
        foreach (var a in c.abilities) if (a != null && a.effects != null && a.effects.Contains(this)) return true;
        return false;
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginGlassCannon(player, card);
    }

    public override string GetDescription() => "Destruye otro objeto, luego tira: 1-5 destruye esto y lootea 2; 6 recarga esto";
}
