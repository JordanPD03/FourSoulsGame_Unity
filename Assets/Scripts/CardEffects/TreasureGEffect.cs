using UnityEngine;

/// <summary>Tesoros del lote G que solo llaman a su rutina en GameManager (Monstro's Tooth, Monster Manual, Mom's Shovel, Mom's Razor, Mom's Box, Modeling Clay).</summary>
[CreateAssetMenu(fileName = "TreasureGEffect", menuName = "Four Souls/Effects/Treasure G (Mom's items...)")]
public class TreasureGEffect : CardEffect
{
    public enum Mode { MonstrosTooth = 0, MonsterManual = 1, MomsShovel = 2, MomsRazor = 3, MomsBox = 4, ModelingClay = 5 }
    public Mode mode = Mode.MonstrosTooth;

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return false;
        switch (mode)
        {
            case Mode.MonstrosTooth: return gameManager.HasMonstrosToothTarget(owner); // nadie tiene objetos que destruir: no entra en la cadena
            case Mode.MonsterManual: return gameManager.HasMonsterManualTarget();
            case Mode.MomsShovel: return gameManager.HasShovelTarget(owner);
            case Mode.ModelingClay: return gameManager.HasClayTarget(null);
            default: return true;
        }
    }

    /// <summary>Disparadores (inicio de turno): sin objetivos no entra en la cadena (Monstro's Tooth sin objetos ajenos, Monster Manual sin monstruos).</summary>
    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx)
    {
        if (gameManager == null) return false;
        if (mode == Mode.MonstrosTooth || mode == Mode.MonsterManual) return CanPlayNow(gameManager, owner);
        return base.CanTriggerWith(gameManager, owner, ctx);
    }

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        switch (mode)
        {
            case Mode.MonstrosTooth: gameManager.BeginMonstrosTooth(player, card); break;
            case Mode.MonsterManual: gameManager.BeginMonsterManual(player); break;
            case Mode.MomsShovel: gameManager.BeginMomsShovel(player, card); break;
            case Mode.MomsRazor: gameManager.BeginMomsRazor(player, card); break;
            case Mode.MomsBox: gameManager.BeginMomsBox(player, card); break;
            case Mode.ModelingClay: gameManager.BeginModelingClay(player, card); break;
        }
    }

    public override string GetDescription()
    {
        switch (mode)
        {
            case Mode.MonstrosTooth: return "Un jugador al azar destruye un objeto no eterno que controle";
            case Mode.MonsterManual: return "El jugador activo debe atacar al monstruo elegido este turno";
            case Mode.MomsShovel: return "Destruye esto: roba un alma de otro jugador";
            case Mode.MomsRazor: return "Puedes causar 1 de daño a quien tiró un 6";
            case Mode.MomsBox: return "Puedes lootear 1 y luego descartar una carta de Loot";
            default: return "Esto se vuelve una copia de un objeto no eterno";
        }
    }
}
