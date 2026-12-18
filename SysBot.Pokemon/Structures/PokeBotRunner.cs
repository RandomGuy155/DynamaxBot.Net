using System.Threading;
using PKHeX.Core;
using SysBot.Base;

namespace SysBot.Pokemon;

public interface IPokeBotRunner
{
    PokeBotHubConfig Config { get; }
    bool RunOnce { get; }
    bool IsRunning { get; }

    void StartAll();
    void StopAll();
    void InitializeStart();

    void Add(PokeRoutineExecutorBase newbot);
    void Remove(IConsoleBotConfig state, bool callStop);

    BotSource<PokeBotState>? GetBot(PokeBotState state);
    PokeRoutineExecutorBase CreateBotFromConfig(PokeBotState cfg);
    bool SupportsRoutine(PokeRoutineType pokeRoutineType);
}

public abstract class PokeBotRunner<T>(PokeRaidHub<T> hub, RaidFactory<T> factory) : BotRunner<PokeBotState>, IPokeBotRunner where T : PKM, new()
{
    public PokeRaidHub<T> Hub => hub;

    public PokeBotHubConfig Config => Hub.Config;

    protected PokeBotRunner(PokeBotHubConfig config, RaidFactory<T> factory) : this(new PokeRaidHub<T>(config), factory)
    {
    }

    protected virtual void AddIntegrations() { }

    public override void Add(RoutineExecutor<PokeBotState> bot) => base.Add(bot);

    public override void StartAll()
    {
        InitializeStart();

        if (!Hub.Config.SkipConsoleBotCreation)
            base.StartAll();
    }

    public override void InitializeStart()
    {
        if (RunOnce)
            return;

        AddIntegrations();

        base.InitializeStart();
    }

    public override void StopAll()
    {
        base.StopAll();
        Thread.Sleep(100);
    }

    public override void PauseAll()
    {
        if (!Hub.Config.SkipConsoleBotCreation)
            base.PauseAll();
    }

    public override void ResumeAll()
    {
        if (!Hub.Config.SkipConsoleBotCreation)
            base.ResumeAll();
    }

    public PokeRoutineExecutorBase CreateBotFromConfig(PokeBotState cfg) => factory.CreateBot(Hub, cfg);
    public BotSource<PokeBotState>? GetBot(PokeBotState state) => base.GetBot(state);
    void IPokeBotRunner.Remove(IConsoleBotConfig state, bool callStop) => Remove(state, callStop);
    public void Add(PokeRoutineExecutorBase newbot) => Add((RoutineExecutor<PokeBotState>)newbot);
    public bool SupportsRoutine(PokeRoutineType t) => factory.SupportsRoutine(t);
}