using PKHeX.Core;
using PKHeX.Drawing.PokeSprite;

namespace SysBot.Pokemon.WinForms;

public static class InitUtil
{
    public static void InitializeStubs(ProgramMode mode, string trainer, LanguageID language)
    {
        Trainer = trainer;
        Language = language;
        var sav = GetFakeSaveFile(mode);
        SetUpSpriteCreator(sav);
    }

    private static string Trainer { get; set; } = "SysBot";
    private static LanguageID Language { get; set; } = LanguageID.English;
    private static SaveFile Get(GameVersion version) => BlankSaveFile.Get(version, Trainer, Language);

    private static SaveFile GetFakeSaveFile(ProgramMode mode) => mode switch
    {
        ProgramMode.Switch => Get(GameVersion.SW),
        _                  => throw new System.ArgumentOutOfRangeException(nameof(mode)),
    };

    private static void SetUpSpriteCreator(SaveFile sav)
    {
        SpriteUtil.Initialize(sav);
    }
}

