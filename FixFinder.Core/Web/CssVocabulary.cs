namespace FixFinder.Core.Web;

/// <summary>
/// The words CSS knows, as the W3C publishes them, so that a word CSS does not know is found without guessing.
/// </summary>
/// <remarks>
/// The properties are every one named in the W3C's list of all CSS properties (www.w3.org/Style/CSS/all-properties.en.json,
/// read on 12 December 2026) - 753 names, from specifications at every stage, so a property a browser has only
/// begun to support is known too - and those it leaves out that SVG 2 and other W3C specifications define. The colours
/// are the 148 named colours of CSS Color Module Level 4
/// (www.w3.org/TR/css-color-4/#named-colors, read the same day), each with the value it stands for, and the 44 other
/// words that module lets a colour be: transparent, currentcolor and the system colours, deprecated ones included.
/// </remarks>
public static class CssVocabulary
{
    /// <summary>Every CSS property the W3C lists, in lower case.</summary>
    public static IReadOnlySet<string> ListedByTheW3C { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "-webkit-line-clamp", "accent-color", "align-content", "align-items", "align-self", "alignment-baseline",
        "all", "anchor-name", "anchor-scope", "animation", "animation-composition", "animation-delay",
        "animation-delay-end", "animation-delay-start", "animation-direction", "animation-duration", "animation-fill-mode", "animation-iteration-count",
        "animation-name", "animation-play-state", "animation-range", "animation-range-center", "animation-range-end", "animation-range-start",
        "animation-timeline", "animation-timing-function", "animation-trigger", "appearance", "aspect-ratio", "azimuth",
        "backdrop-filter", "backface-visibility", "background", "background-attachment", "background-blend-mode", "background-clip",
        "background-color", "background-image", "background-origin", "background-position", "background-position-block", "background-position-inline",
        "background-position-x", "background-position-y", "background-repeat", "background-repeat-block", "background-repeat-inline", "background-repeat-x",
        "background-repeat-y", "background-size", "background-tbd", "baseline-shift", "baseline-source", "block-ellipsis",
        "block-size", "block-step", "block-step-align", "block-step-insert", "block-step-round", "block-step-size",
        "bookmark-label", "bookmark-level", "bookmark-state", "border", "border-block", "border-block-clip",
        "border-block-color", "border-block-end", "border-block-end-clip", "border-block-end-color", "border-block-end-radius", "border-block-end-style",
        "border-block-end-width", "border-block-start", "border-block-start-clip", "border-block-start-color", "border-block-start-radius", "border-block-start-style",
        "border-block-start-width", "border-block-style", "border-block-width", "border-bottom", "border-bottom-clip", "border-bottom-color",
        "border-bottom-left-radius", "border-bottom-radius", "border-bottom-right-radius", "border-bottom-style", "border-bottom-width", "border-boundary",
        "border-clip", "border-collapse", "border-color", "border-end-end-radius", "border-end-start-radius", "border-image",
        "border-image-outset", "border-image-repeat", "border-image-slice", "border-image-source", "border-image-width", "border-inline",
        "border-inline-clip", "border-inline-color", "border-inline-end", "border-inline-end-clip", "border-inline-end-color", "border-inline-end-radius",
        "border-inline-end-style", "border-inline-end-width", "border-inline-start", "border-inline-start-clip", "border-inline-start-color", "border-inline-start-radius",
        "border-inline-start-style", "border-inline-start-width", "border-inline-style", "border-inline-width", "border-left", "border-left-clip",
        "border-left-color", "border-left-radius", "border-left-style", "border-left-width", "border-limit", "border-radius",
        "border-right", "border-right-clip", "border-right-color", "border-right-radius", "border-right-style", "border-right-width",
        "border-shape", "border-spacing", "border-start-end-radius", "border-start-start-radius", "border-style", "border-top",
        "border-top-clip", "border-top-color", "border-top-left-radius", "border-top-radius", "border-top-right-radius", "border-top-style",
        "border-top-width", "border-width", "bottom", "box-decoration-break", "box-shadow", "box-shadow-blur",
        "box-shadow-color", "box-shadow-offset", "box-shadow-position", "box-shadow-spread", "box-sizing", "box-snap",
        "break-after", "break-before", "break-inside", "caption-side", "caret", "caret-animation",
        "caret-color", "caret-shape", "chains", "clear", "clip", "clip-path",
        "clip-rule", "color", "color-adjust", "color-interpolation-filters", "color-scheme", "column-count",
        "column-fill", "column-gap", "column-height", "column-rule", "column-rule-break", "column-rule-color",
        "column-rule-inset", "column-rule-inset-cap", "column-rule-inset-cap-end", "column-rule-inset-cap-start", "column-rule-inset-end", "column-rule-inset-junction",
        "column-rule-inset-junction-end", "column-rule-inset-junction-start", "column-rule-inset-start", "column-rule-style", "column-rule-visibility-items", "column-rule-width",
        "column-span", "column-width", "column-wrap", "columns", "contain", "contain-intrinsic-block-size",
        "contain-intrinsic-height", "contain-intrinsic-inline-size", "contain-intrinsic-size", "contain-intrinsic-width", "container", "container-name",
        "container-type", "content", "content-visibility", "continue", "corner", "corner-block-end",
        "corner-block-end-shape", "corner-block-start", "corner-block-start-shape", "corner-bottom", "corner-bottom-left", "corner-bottom-left-shape",
        "corner-bottom-right", "corner-bottom-right-shape", "corner-bottom-shape", "corner-end-end", "corner-end-end-shape", "corner-end-start",
        "corner-end-start-shape", "corner-inline-end", "corner-inline-end-shape", "corner-inline-start", "corner-inline-start-shape", "corner-left",
        "corner-left-shape", "corner-right", "corner-right-shape", "corner-shape", "corner-start-end", "corner-start-end-shape",
        "corner-start-start", "corner-start-start-shape", "corner-top", "corner-top-left", "corner-top-left-shape", "corner-top-right",
        "corner-top-right-shape", "corner-top-shape", "counter-increment", "counter-reset", "counter-set", "cue",
        "cue-after", "cue-before", "cursor", "direction", "display", "display-visibility",
        "dominant-baseline", "dynamic-range-limit", "elevation", "empty-cells", "event-trigger", "event-trigger-name",
        "event-trigger-source", "field-sizing", "fill", "fill-break", "fill-color", "fill-image",
        "fill-opacity", "fill-origin", "fill-position", "fill-repeat", "fill-rule", "fill-size",
        "filter", "fit-tolerance", "flex", "flex-basis", "flex-direction", "flex-flow",
        "flex-grow", "flex-shrink", "flex-wrap", "float", "float-defer", "float-offset",
        "float-reference", "flood-color", "flood-opacity", "flow", "flow-from", "flow-into",
        "flow-tolerance", "font", "font-family", "font-feature-settings", "font-kerning", "font-language-override",
        "font-optical-sizing", "font-palette", "font-size", "font-size-adjust", "font-stretch", "font-style",
        "font-synthesis", "font-synthesis-position", "font-synthesis-small-caps", "font-synthesis-style", "font-synthesis-weight", "font-variant",
        "font-variant-alternates", "font-variant-caps", "font-variant-east-asian", "font-variant-emoji", "font-variant-ligatures", "font-variant-numeric",
        "font-variant-position", "font-variation-settings", "font-weight", "font-width", "footnote-display", "footnote-policy",
        "forced-color-adjust", "frame-sizing", "gap", "glyph-orientation-vertical", "grid", "grid-area",
        "grid-auto-columns", "grid-auto-flow", "grid-auto-rows", "grid-column", "grid-column-end", "grid-column-start",
        "grid-row", "grid-row-end", "grid-row-start", "grid-template", "grid-template-areas", "grid-template-columns",
        "grid-template-rows", "hanging-punctuation", "height", "hyphenate-character", "hyphenate-limit-chars", "hyphenate-limit-last",
        "hyphenate-limit-lines", "hyphenate-limit-zone", "hyphens", "image-animation", "image-orientation", "image-rendering",
        "image-resolution", "initial-letter", "initial-letter-align", "initial-letter-wrap", "inline-size", "inline-sizing",
        "input-security", "inset", "inset-block", "inset-block-end", "inset-block-start", "inset-inline",
        "inset-inline-end", "inset-inline-start", "interactivity", "interest-delay", "interest-delay-end", "interest-delay-start",
        "interpolate-size", "isolation", "item-cross", "item-direction", "item-flow", "item-pack",
        "item-track", "item-wrap", "justify-content", "justify-items", "justify-self", "left",
        "letter-spacing", "lighting-color", "line-break", "line-clamp", "line-fit-edge", "line-grid",
        "line-height", "line-height-step", "line-padding", "line-snap", "link-parameters", "list-style",
        "list-style-image", "list-style-position", "list-style-type", "margin", "margin-block", "margin-block-end",
        "margin-block-start", "margin-bottom", "margin-break", "margin-inline", "margin-inline-end", "margin-inline-start",
        "margin-left", "margin-right", "margin-top", "margin-trim", "marker", "marker-end",
        "marker-knockout-left", "marker-knockout-right", "marker-mid", "marker-pattern", "marker-segment", "marker-side",
        "marker-start", "mask", "mask-border", "mask-border-mode", "mask-border-outset", "mask-border-repeat",
        "mask-border-slice", "mask-border-source", "mask-border-width", "mask-clip", "mask-composite", "mask-image",
        "mask-mode", "mask-origin", "mask-position", "mask-repeat", "mask-size", "mask-type",
        "max-block-size", "max-height", "max-inline-size", "max-lines", "max-size", "max-width",
        "min-block-size", "min-height", "min-inline-size", "min-intrinsic-sizing", "min-size", "min-width",
        "mix-blend-mode", "nav-down", "nav-left", "nav-right", "nav-up", "object-fit",
        "object-position", "offset", "offset-anchor", "offset-distance", "offset-path", "offset-position",
        "offset-rotate", "opacity", "order", "orphans", "outline", "outline-color",
        "outline-offset", "outline-style", "outline-width", "overflow", "overflow-anchor", "overflow-block",
        "overflow-clip-margin", "overflow-clip-margin-block", "overflow-clip-margin-block-end", "overflow-clip-margin-block-start", "overflow-clip-margin-bottom", "overflow-clip-margin-inline",
        "overflow-clip-margin-inline-end", "overflow-clip-margin-inline-start", "overflow-clip-margin-left", "overflow-clip-margin-right", "overflow-clip-margin-top", "overflow-inline",
        "overflow-wrap", "overflow-x", "overflow-y", "overlay", "overscroll-behavior", "overscroll-behavior-block",
        "overscroll-behavior-inline", "overscroll-behavior-x", "overscroll-behavior-y", "padding", "padding-block", "padding-block-end",
        "padding-block-start", "padding-bottom", "padding-inline", "padding-inline-end", "padding-inline-start", "padding-left",
        "padding-right", "padding-top", "page", "page-break-after", "page-break-before", "page-break-inside",
        "pause", "pause-after", "pause-before", "perspective", "perspective-origin", "pitch",
        "pitch-range", "place-content", "place-items", "place-self", "play-during", "pointer-events",
        "pointer-timeline", "pointer-timeline-axis", "pointer-timeline-name", "position", "position-anchor", "position-area",
        "position-try", "position-try-fallbacks", "position-try-order", "position-visibility", "print-color-adjust", "property-name",
        "quotes", "reading-flow", "reading-order", "region-fragment", "resize", "rest",
        "rest-after", "rest-before", "richness", "right", "rotate", "row-gap",
        "row-rule", "row-rule-break", "row-rule-color", "row-rule-inset", "row-rule-inset-cap", "row-rule-inset-cap-end",
        "row-rule-inset-cap-start", "row-rule-inset-end", "row-rule-inset-junction", "row-rule-inset-junction-end", "row-rule-inset-junction-start", "row-rule-inset-start",
        "row-rule-style", "row-rule-visibility-items", "row-rule-width", "ruby-align", "ruby-merge", "ruby-overhang",
        "ruby-position", "rule", "rule-break", "rule-color", "rule-inset", "rule-inset-cap",
        "rule-inset-end", "rule-inset-junction", "rule-inset-start", "rule-overlap", "rule-style", "rule-visibility-items",
        "rule-width", "running", "scale", "scroll-axis-lock", "scroll-behavior", "scroll-initial-target",
        "scroll-margin", "scroll-margin-block", "scroll-margin-block-end", "scroll-margin-block-start", "scroll-margin-bottom", "scroll-margin-inline",
        "scroll-margin-inline-end", "scroll-margin-inline-start", "scroll-margin-left", "scroll-margin-right", "scroll-margin-top", "scroll-marker-group",
        "scroll-padding", "scroll-padding-block", "scroll-padding-block-end", "scroll-padding-block-start", "scroll-padding-bottom", "scroll-padding-inline",
        "scroll-padding-inline-end", "scroll-padding-inline-start", "scroll-padding-left", "scroll-padding-right", "scroll-padding-top", "scroll-snap-align",
        "scroll-snap-stop", "scroll-snap-type", "scroll-start-target", "scroll-target-group", "scroll-timeline", "scroll-timeline-axis",
        "scroll-timeline-name", "scrollbar-color", "scrollbar-gutter", "scrollbar-width", "shape-image-threshold", "shape-inside",
        "shape-margin", "shape-outside", "size", "slider-orientation", "spatial-navigation-action", "spatial-navigation-contain",
        "spatial-navigation-function", "speak", "speak-as", "speak-header", "speak-numeral", "speak-punctuation",
        "speech-rate", "stress", "string-set", "stroke", "stroke-align", "stroke-alignment",
        "stroke-break", "stroke-color", "stroke-dash-corner", "stroke-dash-justify", "stroke-dashadjust", "stroke-dasharray",
        "stroke-dashcorner", "stroke-dashoffset", "stroke-image", "stroke-linecap", "stroke-linejoin", "stroke-miterlimit",
        "stroke-opacity", "stroke-origin", "stroke-position", "stroke-repeat", "stroke-size", "stroke-width",
        "tab-size", "table-layout", "text-align", "text-align-all", "text-align-last", "text-autospace",
        "text-autospace-size", "text-box", "text-box-edge", "text-box-trim", "text-combine-upright", "text-decoration",
        "text-decoration-color", "text-decoration-inset", "text-decoration-line", "text-decoration-skip", "text-decoration-skip-box", "text-decoration-skip-ink",
        "text-decoration-skip-inset", "text-decoration-skip-self", "text-decoration-skip-spaces", "text-decoration-style", "text-decoration-thickness", "text-emphasis",
        "text-emphasis-color", "text-emphasis-position", "text-emphasis-skip", "text-emphasis-style", "text-group-align", "text-indent",
        "text-justify", "text-orientation", "text-overflow", "text-shadow", "text-spacing", "text-spacing-trim",
        "text-transform", "text-underline-offset", "text-underline-position", "text-wrap", "text-wrap-mode", "text-wrap-style",
        "timeline-scope", "timeline-trigger", "timeline-trigger-activation-range", "timeline-trigger-activation-range-end", "timeline-trigger-activation-range-start", "timeline-trigger-active-range",
        "timeline-trigger-active-range-end", "timeline-trigger-active-range-start", "timeline-trigger-name", "timeline-trigger-range", "timeline-trigger-source", "top",
        "transform", "transform-box", "transform-origin", "transform-style", "transition", "transition-behavior",
        "transition-delay", "transition-duration", "transition-property", "transition-timing-function", "translate", "trigger-scope",
        "unicode-bidi", "user-select", "vertical-align", "view-timeline", "view-timeline-axis", "view-timeline-inset",
        "view-timeline-name", "view-transition-class", "view-transition-group", "view-transition-name", "view-transition-scope", "visibility",
        "voice-balance", "voice-duration", "voice-family", "voice-pitch", "voice-range", "voice-rate",
        "voice-stress", "voice-volume", "volume", "white-space", "white-space-collapse", "white-space-trim",
        "widows", "width", "will-change", "window-drag", "word-break", "word-space-transform",
        "word-spacing", "wrap-after", "wrap-before", "wrap-flow", "wrap-inside", "wrap-through",
        "writing-mode", "z-index", "zoom",
    };

    /// <summary>
    /// The properties browsers read in CSS that the W3C's list of CSS properties leaves out, each from the specification
    /// that defines it (each read on 12 December 2026): the properties of SVG 2's property index
    /// (www.w3.org/TR/SVG2/propidx.html) and its d property (www.w3.org/TR/SVG2/paths.html, 9.3.2); touch-action, from
    /// Pointer Events (www.w3.org/TR/pointerevents/); text-size-adjust, from CSS Mobile Text Size Adjustment
    /// (drafts.csswg.org/css-size-adjust/); and the old names browsers must still read - word-wrap, for overflow-wrap
    /// (www.w3.org/TR/css-text-3/), and grid-gap, grid-row-gap and grid-column-gap, for gap, row-gap and column-gap
    /// (www.w3.org/TR/css-gaps-1/).
    /// </summary>
    public static IReadOnlySet<string> DefinedElsewhere { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "color-interpolation", "cx", "cy", "d", "paint-order", "r", "rx", "ry",
        "shape-rendering", "stop-color", "stop-opacity", "text-anchor", "text-rendering", "vector-effect", "x", "y",
        "touch-action", "text-size-adjust", "word-wrap", "grid-gap", "grid-row-gap", "grid-column-gap",
    };

    /// <summary>
    /// Every property a browser reads in CSS, in lower case: those the W3C lists, and those it leaves out that other
    /// specifications define. Custom properties (--name) and vendor-prefixed ones are not here.
    /// </summary>
    public static IReadOnlySet<string> Properties { get; } = new HashSet<string>(ListedByTheW3C.Concat(DefinedElsewhere), StringComparer.Ordinal);

    /// <summary>Each named colour of CSS Color Module Level 4, with the six-digit hexadecimal value it stands for.</summary>
    public static IReadOnlyDictionary<string, string> NamedColours { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["aliceblue"] = "#f0f8ff", ["antiquewhite"] = "#faebd7", ["aqua"] = "#00ffff", ["aquamarine"] = "#7fffd4",
        ["azure"] = "#f0ffff", ["beige"] = "#f5f5dc", ["bisque"] = "#ffe4c4", ["black"] = "#000000",
        ["blanchedalmond"] = "#ffebcd", ["blue"] = "#0000ff", ["blueviolet"] = "#8a2be2", ["brown"] = "#a52a2a",
        ["burlywood"] = "#deb887", ["cadetblue"] = "#5f9ea0", ["chartreuse"] = "#7fff00", ["chocolate"] = "#d2691e",
        ["coral"] = "#ff7f50", ["cornflowerblue"] = "#6495ed", ["cornsilk"] = "#fff8dc", ["crimson"] = "#dc143c",
        ["cyan"] = "#00ffff", ["darkblue"] = "#00008b", ["darkcyan"] = "#008b8b", ["darkgoldenrod"] = "#b8860b",
        ["darkgray"] = "#a9a9a9", ["darkgreen"] = "#006400", ["darkgrey"] = "#a9a9a9", ["darkkhaki"] = "#bdb76b",
        ["darkmagenta"] = "#8b008b", ["darkolivegreen"] = "#556b2f", ["darkorange"] = "#ff8c00", ["darkorchid"] = "#9932cc",
        ["darkred"] = "#8b0000", ["darksalmon"] = "#e9967a", ["darkseagreen"] = "#8fbc8f", ["darkslateblue"] = "#483d8b",
        ["darkslategray"] = "#2f4f4f", ["darkslategrey"] = "#2f4f4f", ["darkturquoise"] = "#00ced1", ["darkviolet"] = "#9400d3",
        ["deeppink"] = "#ff1493", ["deepskyblue"] = "#00bfff", ["dimgray"] = "#696969", ["dimgrey"] = "#696969",
        ["dodgerblue"] = "#1e90ff", ["firebrick"] = "#b22222", ["floralwhite"] = "#fffaf0", ["forestgreen"] = "#228b22",
        ["fuchsia"] = "#ff00ff", ["gainsboro"] = "#dcdcdc", ["ghostwhite"] = "#f8f8ff", ["gold"] = "#ffd700",
        ["goldenrod"] = "#daa520", ["gray"] = "#808080", ["green"] = "#008000", ["greenyellow"] = "#adff2f",
        ["grey"] = "#808080", ["honeydew"] = "#f0fff0", ["hotpink"] = "#ff69b4", ["indianred"] = "#cd5c5c",
        ["indigo"] = "#4b0082", ["ivory"] = "#fffff0", ["khaki"] = "#f0e68c", ["lavender"] = "#e6e6fa",
        ["lavenderblush"] = "#fff0f5", ["lawngreen"] = "#7cfc00", ["lemonchiffon"] = "#fffacd", ["lightblue"] = "#add8e6",
        ["lightcoral"] = "#f08080", ["lightcyan"] = "#e0ffff", ["lightgoldenrodyellow"] = "#fafad2", ["lightgray"] = "#d3d3d3",
        ["lightgreen"] = "#90ee90", ["lightgrey"] = "#d3d3d3", ["lightpink"] = "#ffb6c1", ["lightsalmon"] = "#ffa07a",
        ["lightseagreen"] = "#20b2aa", ["lightskyblue"] = "#87cefa", ["lightslategray"] = "#778899", ["lightslategrey"] = "#778899",
        ["lightsteelblue"] = "#b0c4de", ["lightyellow"] = "#ffffe0", ["lime"] = "#00ff00", ["limegreen"] = "#32cd32",
        ["linen"] = "#faf0e6", ["magenta"] = "#ff00ff", ["maroon"] = "#800000", ["mediumaquamarine"] = "#66cdaa",
        ["mediumblue"] = "#0000cd", ["mediumorchid"] = "#ba55d3", ["mediumpurple"] = "#9370db", ["mediumseagreen"] = "#3cb371",
        ["mediumslateblue"] = "#7b68ee", ["mediumspringgreen"] = "#00fa9a", ["mediumturquoise"] = "#48d1cc", ["mediumvioletred"] = "#c71585",
        ["midnightblue"] = "#191970", ["mintcream"] = "#f5fffa", ["mistyrose"] = "#ffe4e1", ["moccasin"] = "#ffe4b5",
        ["navajowhite"] = "#ffdead", ["navy"] = "#000080", ["oldlace"] = "#fdf5e6", ["olive"] = "#808000",
        ["olivedrab"] = "#6b8e23", ["orange"] = "#ffa500", ["orangered"] = "#ff4500", ["orchid"] = "#da70d6",
        ["palegoldenrod"] = "#eee8aa", ["palegreen"] = "#98fb98", ["paleturquoise"] = "#afeeee", ["palevioletred"] = "#db7093",
        ["papayawhip"] = "#ffefd5", ["peachpuff"] = "#ffdab9", ["peru"] = "#cd853f", ["pink"] = "#ffc0cb",
        ["plum"] = "#dda0dd", ["powderblue"] = "#b0e0e6", ["purple"] = "#800080", ["rebeccapurple"] = "#663399",
        ["red"] = "#ff0000", ["rosybrown"] = "#bc8f8f", ["royalblue"] = "#4169e1", ["saddlebrown"] = "#8b4513",
        ["salmon"] = "#fa8072", ["sandybrown"] = "#f4a460", ["seagreen"] = "#2e8b57", ["seashell"] = "#fff5ee",
        ["sienna"] = "#a0522d", ["silver"] = "#c0c0c0", ["skyblue"] = "#87ceeb", ["slateblue"] = "#6a5acd",
        ["slategray"] = "#708090", ["slategrey"] = "#708090", ["snow"] = "#fffafa", ["springgreen"] = "#00ff7f",
        ["steelblue"] = "#4682b4", ["tan"] = "#d2b48c", ["teal"] = "#008080", ["thistle"] = "#d8bfd8",
        ["tomato"] = "#ff6347", ["turquoise"] = "#40e0d0", ["violet"] = "#ee82ee", ["wheat"] = "#f5deb3",
        ["white"] = "#ffffff", ["whitesmoke"] = "#f5f5f5", ["yellow"] = "#ffff00", ["yellowgreen"] = "#9acd32",
    };

    /// <summary>The other words CSS Color Module Level 4 lets a colour be: transparent, currentcolor and the system colours.</summary>
    public static IReadOnlySet<string> OtherColourWords { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "accentcolor", "accentcolortext", "activeborder", "activecaption", "activetext", "appworkspace",
        "background", "buttonborder", "buttonface", "buttonhighlight", "buttonshadow", "buttontext",
        "canvas", "canvastext", "captiontext", "currentcolor", "field", "fieldtext",
        "graytext", "highlight", "highlighttext", "inactiveborder", "inactivecaption", "inactivecaptiontext",
        "infobackground", "infotext", "linktext", "mark", "marktext", "menu",
        "menutext", "scrollbar", "selecteditem", "selecteditemtext", "threeddarkshadow", "threedface",
        "threedhighlight", "threedlightshadow", "threedshadow", "transparent", "visitedtext", "window",
        "windowframe", "windowtext",
    };

    /// <summary>The words every CSS property takes, whatever else it takes.</summary>
    public static IReadOnlySet<string> EveryPropertysWords { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "inherit", "initial", "unset", "revert", "revert-layer",
    };

    /// <summary>Whether a word, in any case - CSS does not mind - is a colour.</summary>
    public static bool IsColourWord(string word) =>
        NamedColours.ContainsKey(word.ToLowerInvariant()) || OtherColourWords.Contains(word.ToLowerInvariant());
}
