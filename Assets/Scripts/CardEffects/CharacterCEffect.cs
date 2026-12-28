using UnityEngine;

/// <summary>Eternos del lote C: Infestation (lootea N, luego descarta M) y Gimpy (al recibir daño, elige uno).</summary>
[CreateAssetMenu(fileName = "CharacterCEffect", menuName = "Four Souls/Effects/Personajes C")]
public class CharacterCEffect : CardEffect
{
    public enum Mode { LootThenDiscard = 0, GimpyChoice = 1 }
    public Mode mode = Mode.LootThenDiscard;
    [Tooltip("LootThenDiscard: cartas que lootea")] public int loot = 2;
    [Tooltip("LootThenDiscard: cartas de Loot que luego descarta")] public int discard = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.LootThenDiscard: gameManager.BeginLootThenDiscard(player, loot, discard); break;
            case Mode.GimpyChoice: gameManager.BeginGimpyChoice(player, card); break;
        }
    }

    public override string GetDescription() => mode == Mode.GimpyChoice
        ? "Elige uno: gana 2¢; lootea 1 y descarta 1 carta de Loot; o +2 de ataque hasta el final del turno"
        : $"Lootea {loot}, luego descarta {discard} carta(s) de Loot";
}
