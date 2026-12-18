using System;
using PKHeX.Core;

namespace SysBot.Pokemon;

public sealed class RaidFactory8SWSH : RaidFactory<PK8>
{
    public override PokeRoutineExecutorBase CreateBot(PokeRaidHub<PK8> Hub, PokeBotState cfg) => cfg.NextRoutineType switch
    {
        PokeRoutineType.DynamaxAdventure => new DynamaxAdventureBot(cfg, Hub),
        _ => throw new ArgumentException(nameof(cfg.NextRoutineType)),
    };

    public override bool SupportsRoutine(PokeRoutineType type) => type == PokeRoutineType.DynamaxAdventure;
}
