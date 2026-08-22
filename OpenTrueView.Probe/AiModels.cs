namespace OpenTrueView.Probe;

/// <summary>
/// One detector somebody could put on this machine, and what it costs legally.
///
/// <para><see cref="Licence"/> is the whole reason this table exists rather than a paragraph in a
/// README. OpenTrueView ships inside a product that is sold, and handing model choice to the site -
/// which is the right call for every other reason - hands the licence question to every site, one
/// of which will download an AGPL checkpoint and put the product in breach with nobody at this end
/// knowing. Naming the permitted ones, and naming the banned one <b>in the same list</b>, is the
/// cheapest possible mitigation and is most of what a non-bundled model costs.</para>
/// </summary>
public sealed record AiModel(
    string Name,
    string Licence,
    string Url,
    string What,
    bool Permitted);

/// <summary>
/// What to install, where to get it, and the one thing not to. Shared by <c>config ai</c> and the
/// settings panel so the two cannot come to disagree about what is allowed.
/// </summary>
public static class AiModels
{
    /// <summary>
    /// The inference runtime. MIT, and note this is a <b>separate</b> question from the model -
    /// running an Apache-2.0 model under it is fine and running an AGPL one is not, whichever
    /// runtime executes it.
    /// </summary>
    public const string RuntimeName = "ONNX Runtime";
    public const string RuntimeUrl = "https://onnxruntime.ai";
    public const string RuntimeLicence = "MIT";

    /// <summary>
    /// Deliberately no file names or byte counts here.
    ///
    /// <para>Release assets get renamed between versions, and a confidently wrong filename printed
    /// next to a download link is worse than no filename - this file already records what it cost
    /// to ship pages asserting this property's own camera counts and subnet as though they were
    /// general facts. The project, the licence and what to look for are stable; the asset name is
    /// not.</para>
    /// </summary>
    public static readonly AiModel[] All =
    [
        new("YOLOX (nano or tiny)", "Apache-2.0",
            "https://github.com/Megvii-BaseDetection/YOLOX",
            "80 COCO classes including person, car, truck, bus, bicycle. The nano and tiny "
            + "variants are the ones sized for a CPU. Export to ONNX is in the repository.",
            Permitted: true),

        new("NanoDet-Plus", "Apache-2.0",
            "https://github.com/RangiLyu/nanodet",
            "Same COCO classes, built for CPU and mobile. The smallest thing here that is still "
            + "worth pointing at a camera.",
            Permitted: true),

        new("MobileNet-SSD", "Apache-2.0",
            "https://github.com/onnx/models",
            "The oldest and least accurate of the three, and the easiest to find already "
            + "converted to ONNX. Fine for person-or-not on a fixed camera.",
            Permitted: true),

        new("Ultralytics YOLO (v5, v8, v11)", "AGPL-3.0",
            "https://github.com/ultralytics/ultralytics",
            "DO NOT USE. AGPL-3.0, which reaches software that is sold or offered over a network - "
            + "which OpenTrueView is. It is listed here so that somebody searching for 'YOLO onnx' and "
            + "finding this first is told before they download it, rather than after. A commercial "
            + "licence from Ultralytics is the other way to use it, and is a decision for whoever "
            + "sells the product rather than for whoever installs it.",
            Permitted: false)
    ];

    public static IEnumerable<AiModel> Permitted => All.Where(m => m.Permitted);
    public static IEnumerable<AiModel> Banned => All.Where(m => !m.Permitted);

    /// <summary>
    /// The one paragraph a person needs before they go looking, in the settings page's own
    /// explanation and at the top of <c>config ai</c>. Kept here so both read the same words.
    /// </summary>
    public const string Summary =
        "OpenTrueView ships no model and no inference runtime, on purpose - it works without one and " +
        "nothing about the recorder changes until a detector is configured. What you install is a " +
        "small object-detection model and something to run it, both of them yours rather than " +
        "ours. It runs on this machine: no account, no API key, no internet, and no footage " +
        "leaves the property.";

    /// <summary>
    /// The licence rule, stated as a rule rather than as a table row.
    ///
    /// <para>Model <i>weights</i> carry their own terms, separate from the code that runs them,
    /// and that is the part people miss - it is the real content of "this needs something fetched
    /// from outside".</para>
    /// </summary>
    public const string LicenceRule =
        "Use an Apache-2.0 or MIT model. Ultralytics YOLO (v5/v8/v11) is AGPL-3.0 and must not be " +
        "used here. Check the weights as well as the code: a permissively licensed project can " +
        "publish checkpoints trained on data with terms of its own.";
}
