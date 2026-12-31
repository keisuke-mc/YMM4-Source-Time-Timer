using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin.Shape;
using YukkuriMovieMaker.Project;

namespace YMM4SourceTimeTimer;

public enum TimerDisplayFormat
{
    [Display(Name = "秒")]
    Seconds,
    [Display(Name = "分:秒")]
    MinutesSeconds,
    [Display(Name = "時:分:秒")]
    HoursMinutesSeconds,
}

public enum MissingVideoBehavior
{
    [Display(Name = "前回の値を維持")]
    KeepLastValue,
    [Display(Name = "非表示")]
    Hide,
    [Display(Name = "0秒に戻す")]
    ResetToZero,
}

internal sealed class SourceTimeTimerParameter(SharedDataStore? sharedData) : ShapeParameterBase(sharedData)
{
    private bool _videoLinkEnabled = true;
    private TimerDisplayFormat _displayFormat = TimerDisplayFormat.MinutesSeconds;
    private MissingVideoBehavior _missingVideoBehavior = MissingVideoBehavior.KeepLastValue;
    private string _font = "Meiryo";
    private Color _color = Colors.White;

    [Display(Name = "動画連動")]
    [ToggleSlider]
    public bool VideoLinkEnabled
    {
        get => _videoLinkEnabled;
        set => Set(ref _videoLinkEnabled, value);
    }

    [Display(Name = "参照レイヤー (0=自動)")]
    [AnimationSlider("F0", "", 0, 100)]
    public Animation ReferenceLayer { get; } = new(0, 0, 100);

    [Display(Name = "表示オフセット")]
    [AnimationSlider("F2", "秒", -86400, 86400)]
    public Animation OffsetSeconds { get; } = new(0, -86400, 86400);

    [Display(Name = "表示形式")]
    [EnumComboBox]
    public TimerDisplayFormat DisplayFormat
    {
        get => _displayFormat;
        set => Set(ref _displayFormat, value);
    }

    [Display(Name = "小数点以下の桁数")]
    [AnimationSlider("F0", "桁", 0, 3)]
    public Animation DecimalPlaces { get; } = new(2, 0, 3);

    [Display(Name = "動画がない場合")]
    [EnumComboBox]
    public MissingVideoBehavior MissingBehavior
    {
        get => _missingVideoBehavior;
        set => Set(ref _missingVideoBehavior, value);
    }

    [Display(GroupName = "外観", Name = "フォント")]
    [FontComboBox]
    public string Font
    {
        get => _font;
        set => Set(ref _font, value);
    }

    [Display(GroupName = "外観", Name = "文字サイズ")]
    [AnimationSlider("F0", "px", 8, 200)]
    public Animation FontSize { get; } = new(48, 1, 1000);

    [Display(GroupName = "外観", Name = "文字色")]
    [ColorPicker]
    public Color Color
    {
        get => _color;
        set => Set(ref _color, value);
    }

    public SourceTimeTimerParameter() : this(null)
    {
    }

    public override IEnumerable<string> CreateMaskExoFilter(
        int keyFrameIndex,
        ExoOutputDescription desc,
        ShapeMaskExoOutputDescription shapeMaskParameters) => [];

    public override IEnumerable<string> CreateShapeItemExoFilter(int keyFrameIndex, ExoOutputDescription desc) => [];

    public override IShapeSource CreateShapeSource(IGraphicsDevicesAndContext devices) =>
        new SourceTimeTimerSource(devices, this);

    protected override IEnumerable<IAnimatable> GetAnimatables() =>
        [ReferenceLayer, OffsetSeconds, DecimalPlaces, FontSize];

    protected override void LoadSharedData(SharedDataStore store)
    {
        store.Load<SharedData>()?.CopyTo(this);
    }

    protected override void SaveSharedData(SharedDataStore store)
    {
        store.Save(new SharedData(this));
    }

    private sealed class SharedData
    {
        public Animation ReferenceLayer { get; } = new(0, 0, 100);
        public Animation OffsetSeconds { get; } = new(0, -86400, 86400);
        public Animation DecimalPlaces { get; } = new(2, 0, 3);
        public Animation FontSize { get; } = new(48, 1, 1000);
        public bool VideoLinkEnabled { get; set; }
        public TimerDisplayFormat DisplayFormat { get; set; }
        public MissingVideoBehavior MissingBehavior { get; set; }
        public string Font { get; set; } = "Meiryo";
        public Color Color { get; set; } = Colors.White;

        public SharedData(SourceTimeTimerParameter parameter)
        {
            ReferenceLayer.CopyFrom(parameter.ReferenceLayer);
            OffsetSeconds.CopyFrom(parameter.OffsetSeconds);
            DecimalPlaces.CopyFrom(parameter.DecimalPlaces);
            FontSize.CopyFrom(parameter.FontSize);
            VideoLinkEnabled = parameter.VideoLinkEnabled;
            DisplayFormat = parameter.DisplayFormat;
            MissingBehavior = parameter.MissingBehavior;
            Font = parameter.Font;
            Color = parameter.Color;
        }

        public void CopyTo(SourceTimeTimerParameter parameter)
        {
            parameter.ReferenceLayer.CopyFrom(ReferenceLayer);
            parameter.OffsetSeconds.CopyFrom(OffsetSeconds);
            parameter.DecimalPlaces.CopyFrom(DecimalPlaces);
            parameter.FontSize.CopyFrom(FontSize);
            parameter.VideoLinkEnabled = VideoLinkEnabled;
            parameter.DisplayFormat = DisplayFormat;
            parameter.MissingBehavior = MissingBehavior;
            parameter.Font = Font;
            parameter.Color = Color;
        }
    }
}
