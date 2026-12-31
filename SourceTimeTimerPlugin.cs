using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin.Shape;
using YukkuriMovieMaker.Project;

namespace YMM4SourceTimeTimer;

public sealed class SourceTimeTimerPlugin : IShapePlugin
{
    public string Name => "Source Time Timer";

    public bool IsExoShapeSupported => false;

    public bool IsExoMaskSupported => false;

    public IShapeParameter CreateShapeParameter(SharedDataStore? sharedData) =>
        new SourceTimeTimerParameter(sharedData);
}
