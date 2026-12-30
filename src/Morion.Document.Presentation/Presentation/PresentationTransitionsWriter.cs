using System;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

/// <summary>
/// Complete PresentationML slide transition serializer and parser covering all 21 ECMA-376 transitions,
/// all Office 2010 <c>p14:*</c> transitions (wrapped in <c>mc:AlternateContent</c>),
/// all 12 Office 2013 <c>p15:prstTrans</c> transitions (wrapped in <c>mc:AlternateContent</c>),
/// and Office 2019+ <c>p159:morph</c>.
/// </summary>
internal static class PresentationTransitionsWriter
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace Mc = PresentationEnterpriseXmlWriter.Mc;
    private static readonly XNamespace P14 = PresentationEnterpriseXmlWriter.P14;
    internal static readonly XNamespace P15 = "http://schemas.microsoft.com/office/powerpoint/2012/main";
    private static readonly XNamespace P159 = PresentationEnterpriseXmlWriter.P159;

    public static XElement? BuildTransitionElement(SlideTransitionModel? transition)
    {
        if (transition is null) return null;

        if (transition.Kind == SlideTransitionKind.None &&
            !transition.AdvanceAfterMs.HasValue &&
            !transition.AdvanceOnClick.HasValue)
        {
            return null;
        }

        string spd = transition.Speed switch
        {
            SlideTransitionSpeed.Slow => "slow",
            SlideTransitionSpeed.Fast => "fast",
            _ => "med"
        };

        if (transition.Kind == SlideTransitionKind.Morph)
        {
            XElement choiceTrans = CreateTransitionShell(spd, transition.AdvanceOnClick, transition.AdvanceAfterMs, transition.DurationMs);
            choiceTrans.Add(new XElement(P159 + "morph",
                new XAttribute(XNamespace.Xmlns + "p159", P159.NamespaceName),
                new XAttribute("option", "byObject")));
            return WrapInAlternateContent("p159", P159, choiceTrans, spd, transition.AdvanceOnClick, transition.AdvanceAfterMs);
        }

        if (TryBuildP14Effect(transition, out XElement? p14Effect))
        {
            XElement choiceTrans = CreateTransitionShell(spd, transition.AdvanceOnClick, transition.AdvanceAfterMs, transition.DurationMs);
            choiceTrans.Add(p14Effect!);
            return WrapInAlternateContent("p14", P14, choiceTrans, spd, transition.AdvanceOnClick, transition.AdvanceAfterMs);
        }

        if (TryGetP15PresetName(transition.Kind, out string? p15Preset))
        {
            var prstTrans = new XElement(P15 + "prstTrans", new XAttribute("prst", p15Preset!));
            if (transition.InvertX == true) prstTrans.Add(new XAttribute("invX", "1"));
            if (transition.InvertY == true) prstTrans.Add(new XAttribute("invY", "1"));

            XElement choiceTrans = CreateTransitionShell(spd, transition.AdvanceOnClick, transition.AdvanceAfterMs, transition.DurationMs);
            choiceTrans.Add(prstTrans);
            return WrapInAlternateContent("p15", P15, choiceTrans, spd, transition.AdvanceOnClick, transition.AdvanceAfterMs);
        }

        XElement? effect = BuildStandardTransitionEffect(transition.Kind, transition.Direction, transition.WheelSpokes, transition.ThroughBlack);
        if (transition.DurationMs.HasValue)
        {
            XElement choiceTrans = CreateTransitionShell(spd, transition.AdvanceOnClick, transition.AdvanceAfterMs, transition.DurationMs);
            if (effect is not null) choiceTrans.Add(effect);
            XElement fallbackTrans = CreateTransitionShell(spd, transition.AdvanceOnClick, transition.AdvanceAfterMs, durationMs: null);
            if (effect is not null) fallbackTrans.Add(new XElement(effect));
            return new XElement(Mc + "AlternateContent",
                new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                new XElement(Mc + "Choice",
                    new XAttribute(XNamespace.Xmlns + "p14", P14.NamespaceName),
                    new XAttribute("Requires", "p14"),
                    choiceTrans),
                new XElement(Mc + "Fallback", fallbackTrans));
        }

        XElement el = CreateTransitionShell(spd, transition.AdvanceOnClick, transition.AdvanceAfterMs, durationMs: null);
        if (effect is not null) el.Add(effect);
        return el;
    }

    public static PresentationReadTransition? ReadTransition(XElement slideRoot)
    {
        XElement? transEl = slideRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "transition");
        string? requiresPrefix = null;
        if (transEl is null)
        {
            XElement? fallbackTrans = null;
            foreach (XElement alt in slideRoot.Elements().Where(e => e.Name.LocalName == "AlternateContent"))
            {
                foreach (XElement choice in alt.Elements().Where(e => e.Name.LocalName == "Choice"))
                {
                    XElement? choiceTrans = choice.Elements().FirstOrDefault(e => e.Name.LocalName == "transition");
                    if (choiceTrans is not null)
                    {
                        transEl = choiceTrans;
                        requiresPrefix = (string?)choice.Attribute("Requires");
                        break;
                    }
                }

                if (transEl is not null)
                {
                    break;
                }

                fallbackTrans ??= alt.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "transition");
            }

            transEl ??= fallbackTrans;
        }

        if (transEl is null) return null;

        SlideTransitionSpeed speed = ((string?)transEl.Attribute("spd")) switch
        {
            "slow" => SlideTransitionSpeed.Slow,
            "fast" => SlideTransitionSpeed.Fast,
            _ => SlideTransitionSpeed.Medium
        };
        bool advClick = (string?)transEl.Attribute("advClick") is not ("0" or "false");
        int? advTm = int.TryParse((string?)transEl.Attribute("advTm"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) ? ms : null;
        int? durMs = int.TryParse((string?)transEl.Attribute(P14 + "dur"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int dms) ? dms : null;

        XElement? effectEl = transEl.Elements().FirstOrDefault(e => e.Name.LocalName is not ("sndAc" or "extLst"));
        string? rawName = effectEl?.Name.LocalName;
        string? p15Preset = string.Equals(rawName, "prstTrans", StringComparison.Ordinal)
            ? (string?)effectEl?.Attribute("prst")
            : null;

        SlideTransitionKind kind = ResolveKindFromEffect(effectEl, rawName, p15Preset);
        bool isMorph = kind == SlideTransitionKind.Morph;

        string? orientation = (string?)effectEl?.Attribute("orient");
        string? dir = (string?)effectEl?.Attribute("dir")
            ?? orientation
            ?? (string?)effectEl?.Attribute("option");
        bool? throughBlack = effectEl?.Attribute("thruBlk") is { } thruAttr
            ? (string.Equals(thruAttr.Value, "1", StringComparison.Ordinal) ||
               string.Equals(thruAttr.Value, "true", StringComparison.OrdinalIgnoreCase))
            : null;
        int? spokes = int.TryParse((string?)effectEl?.Attribute("spokes"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sp) ? sp : null;
        string? pattern = (string?)effectEl?.Attribute("pattern");
        string? effectiveRawName = p15Preset ?? rawName;

        return new PresentationReadTransition(
            kind,
            effectiveRawName,
            speed,
            dir,
            advClick,
            advTm,
            isMorph,
            durMs,
            spokes,
            pattern,
            requiresPrefix,
            throughBlack,
            orientation);
    }

    private static SlideTransitionKind ResolveKindFromEffect(XElement? effectEl, string? rawName, string? p15Preset)
    {
        if (!string.IsNullOrEmpty(p15Preset))
        {
            return p15Preset switch
            {
                "fallOver" => SlideTransitionKind.FallOver,
                "drape" => SlideTransitionKind.Drape,
                "curtains" => SlideTransitionKind.Curtains,
                "wind" => SlideTransitionKind.Wind,
                "prestige" => SlideTransitionKind.Prestige,
                "fracture" => SlideTransitionKind.Fracture,
                "crush" => SlideTransitionKind.Crush,
                "peelOff" => SlideTransitionKind.PeelOff,
                "pageCurlDouble" => SlideTransitionKind.PageCurlDouble,
                "pageCurlSingle" => SlideTransitionKind.PageCurlSingle,
                "airplane" => SlideTransitionKind.Airplane,
                "origami" => SlideTransitionKind.Origami,
                _ => SlideTransitionKind.None
            };
        }

        if (string.Equals(rawName, "prism", StringComparison.Ordinal) &&
            (string?)effectEl?.Attribute("isContent") is "1" or "true")
        {
            return SlideTransitionKind.Rotate;
        }

        return rawName switch
        {
            "fade" => SlideTransitionKind.Fade,
            "push" => SlideTransitionKind.Push,
            "wipe" => SlideTransitionKind.Wipe,
            "split" => SlideTransitionKind.Split,
            "cut" => SlideTransitionKind.Cut,
            "dissolve" => SlideTransitionKind.Dissolve,
            "cover" => SlideTransitionKind.Cover,
            "blinds" => SlideTransitionKind.Blinds,
            "checker" => SlideTransitionKind.Checker,
            "circle" => SlideTransitionKind.Circle,
            "comb" => SlideTransitionKind.Comb,
            "diamond" => SlideTransitionKind.Diamond,
            "newsflash" => SlideTransitionKind.Newsflash,
            "plus" => SlideTransitionKind.Plus,
            "pull" => SlideTransitionKind.Pull,
            "random" => SlideTransitionKind.Random,
            "randomBar" => SlideTransitionKind.RandomBar,
            "strips" => SlideTransitionKind.Strips,
            "wedge" => SlideTransitionKind.Wedge,
            "wheel" => SlideTransitionKind.Wheel,
            "zoom" => SlideTransitionKind.Zoom,
            "morph" => SlideTransitionKind.Morph,
            "vortex" => SlideTransitionKind.Vortex,
            "switch" => SlideTransitionKind.Switch,
            "flip" => SlideTransitionKind.Flip,
            "ripple" => SlideTransitionKind.Ripple,
            "honeycomb" => SlideTransitionKind.Honeycomb,
            "prism" => SlideTransitionKind.Prism,
            "doors" => SlideTransitionKind.Doors,
            "window" => SlideTransitionKind.Window,
            "ferris" => SlideTransitionKind.Ferris,
            "conveyor" => SlideTransitionKind.Conveyor,
            "glitter" => SlideTransitionKind.Glitter,
            "warp" => SlideTransitionKind.Warp,
            "flythrough" => SlideTransitionKind.Flythrough,
            "flash" => SlideTransitionKind.Flash,
            "shred" => SlideTransitionKind.Shred,
            "reveal" => SlideTransitionKind.Reveal,
            "wheelReverse" => SlideTransitionKind.WheelReverse,
            "gallery" => SlideTransitionKind.Gallery,
            "pan" => SlideTransitionKind.Pan,
            _ => SlideTransitionKind.None
        };
    }

    private static XElement WrapInAlternateContent(
        string prefix,
        XNamespace choiceNs,
        XElement choiceTransition,
        string spd,
        bool? advanceOnClick,
        int? advanceAfterMs)
    {
        XElement fallbackTrans = CreateTransitionShell(spd, advanceOnClick, advanceAfterMs, durationMs: null);
        fallbackTrans.Add(new XElement(P + "fade"));

        var choice = new XElement(Mc + "Choice",
            new XAttribute(XNamespace.Xmlns + prefix, choiceNs.NamespaceName),
            new XAttribute("Requires", prefix),
            choiceTransition);

        if (choiceTransition.Attribute(P14 + "dur") is not null && !string.Equals(prefix, "p14", StringComparison.Ordinal))
        {
            choice.Add(new XAttribute(XNamespace.Xmlns + "p14", P14.NamespaceName));
        }

        return new XElement(Mc + "AlternateContent",
            new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
            choice,
            new XElement(Mc + "Fallback", fallbackTrans));
    }

    private static XElement CreateTransitionShell(string spd, bool? advanceOnClick, int? advanceAfterMs, int? durationMs)
    {
        var el = new XElement(P + "transition", new XAttribute("spd", spd));
        if (durationMs.HasValue)
        {
            el.Add(new XAttribute(P14 + "dur", durationMs.Value.ToString(CultureInfo.InvariantCulture)));
        }

        if (advanceOnClick.HasValue)
        {
            el.Add(new XAttribute("advClick", advanceOnClick.Value ? "1" : "0"));
        }

        if (advanceAfterMs.HasValue)
        {
            el.Add(new XAttribute("advTm", advanceAfterMs.Value.ToString(CultureInfo.InvariantCulture)));
        }

        return el;
    }

    private static bool TryBuildP14Effect(SlideTransitionModel t, out XElement? element)
    {
        switch (t.Kind)
        {
            case SlideTransitionKind.Vortex:
                element = new XElement(P14 + "vortex", new XAttribute("dir", ToSideDirection(t.Direction, "l")));
                return true;
            case SlideTransitionKind.Switch:
                element = new XElement(P14 + "switch", new XAttribute("dir", ToLeftRightDirection(t.Direction, "l")));
                return true;
            case SlideTransitionKind.Flip:
                element = new XElement(P14 + "flip", new XAttribute("dir", ToLeftRightDirection(t.Direction, "l")));
                return true;
            case SlideTransitionKind.Ripple:
                element = new XElement(P14 + "ripple", new XAttribute("dir", ToCornerDirection(t.Direction, "center")));
                return true;
            case SlideTransitionKind.Honeycomb:
                element = new XElement(P14 + "honeycomb");
                return true;
            case SlideTransitionKind.Prism:
            {
                var prism = new XElement(P14 + "prism", new XAttribute("dir", ToSideDirection(t.Direction, "l")));
                if (t.IsContent.HasValue) prism.Add(new XAttribute("isContent", t.IsContent.Value ? "1" : "0"));
                if (t.IsInverted.HasValue) prism.Add(new XAttribute("isInverted", t.IsInverted.Value ? "1" : "0"));
                element = prism;
                return true;
            }
            case SlideTransitionKind.Rotate:
            {
                var rotate = new XElement(P14 + "prism",
                    new XAttribute("dir", ToSideDirection(t.Direction, "l")),
                    new XAttribute("isContent", "1"));
                if (t.IsInverted.HasValue) rotate.Add(new XAttribute("isInverted", t.IsInverted.Value ? "1" : "0"));
                element = rotate;
                return true;
            }
            case SlideTransitionKind.Doors:
                element = new XElement(P14 + "doors", new XAttribute("dir", ToOrientationDirection(t.Direction, "horz")));
                return true;
            case SlideTransitionKind.Window:
                element = new XElement(P14 + "window", new XAttribute("dir", ToOrientationDirection(t.Direction, "horz")));
                return true;
            case SlideTransitionKind.Ferris:
                element = new XElement(P14 + "ferris", new XAttribute("dir", ToLeftRightDirection(t.Direction, "l")));
                return true;
            case SlideTransitionKind.Conveyor:
                element = new XElement(P14 + "conveyor", new XAttribute("dir", ToLeftRightDirection(t.Direction, "l")));
                return true;
            case SlideTransitionKind.Gallery:
                element = new XElement(P14 + "gallery", new XAttribute("dir", ToLeftRightDirection(t.Direction, "l")));
                return true;
            case SlideTransitionKind.Pan:
                element = new XElement(P14 + "pan", new XAttribute("dir", ToSideDirection(t.Direction, "l")));
                return true;
            case SlideTransitionKind.Glitter:
            {
                string pat = string.Equals(t.Pattern, "diamond", StringComparison.OrdinalIgnoreCase) ? "diamond" : "hexagon";
                element = new XElement(P14 + "glitter",
                    new XAttribute("dir", ToSideDirection(t.Direction, "l")),
                    new XAttribute("pattern", pat));
                return true;
            }
            case SlideTransitionKind.Warp:
                element = new XElement(P14 + "warp", new XAttribute("dir", t.Direction == SlideTransitionDirection.Out ? "out" : "in"));
                return true;
            case SlideTransitionKind.Flythrough:
            {
                var ft = new XElement(P14 + "flythrough", new XAttribute("dir", t.Direction == SlideTransitionDirection.Out ? "out" : "in"));
                if (t.HasBounce.HasValue) ft.Add(new XAttribute("hasBounce", t.HasBounce.Value ? "1" : "0"));
                element = ft;
                return true;
            }
            case SlideTransitionKind.Flash:
                element = new XElement(P14 + "flash");
                return true;
            case SlideTransitionKind.Shred:
            {
                string pat = string.Equals(t.Pattern, "rectangle", StringComparison.OrdinalIgnoreCase) ? "rectangle" : "strip";
                element = new XElement(P14 + "shred",
                    new XAttribute("pattern", pat),
                    new XAttribute("dir", t.Direction == SlideTransitionDirection.Out ? "out" : "in"));
                return true;
            }
            case SlideTransitionKind.Reveal:
            {
                var rev = new XElement(P14 + "reveal", new XAttribute("dir", ToLeftRightDirection(t.Direction, "l")));
                if (t.ThroughBlack.HasValue) rev.Add(new XAttribute("thruBlk", t.ThroughBlack.Value ? "1" : "0"));
                element = rev;
                return true;
            }
            case SlideTransitionKind.WheelReverse:
                element = new XElement(P14 + "wheelReverse",
                    new XAttribute("spokes", Math.Clamp(t.WheelSpokes ?? 4, 1, 8).ToString(CultureInfo.InvariantCulture)));
                return true;
            default:
                element = null;
                return false;
        }
    }

    private static bool TryGetP15PresetName(SlideTransitionKind kind, out string? preset)
    {
        preset = kind switch
        {
            SlideTransitionKind.FallOver => "fallOver",
            SlideTransitionKind.Drape => "drape",
            SlideTransitionKind.Curtains => "curtains",
            SlideTransitionKind.Wind => "wind",
            SlideTransitionKind.Prestige => "prestige",
            SlideTransitionKind.Fracture => "fracture",
            SlideTransitionKind.Crush => "crush",
            SlideTransitionKind.PeelOff => "peelOff",
            SlideTransitionKind.PageCurlDouble => "pageCurlDouble",
            SlideTransitionKind.PageCurlSingle => "pageCurlSingle",
            SlideTransitionKind.Airplane => "airplane",
            SlideTransitionKind.Origami => "origami",
            _ => null
        };
        return preset is not null;
    }

    private static XElement? BuildStandardTransitionEffect(
        SlideTransitionKind kind,
        SlideTransitionDirection direction,
        int? wheelSpokes,
        bool? throughBlack)
    {
        switch (kind)
        {
            case SlideTransitionKind.Fade:
            {
                var fade = new XElement(P + "fade");
                if (throughBlack.HasValue) fade.Add(new XAttribute("thruBlk", throughBlack.Value ? "1" : "0"));
                return fade;
            }
            case SlideTransitionKind.Cut:
            {
                var cut = new XElement(P + "cut");
                if (throughBlack.HasValue) cut.Add(new XAttribute("thruBlk", throughBlack.Value ? "1" : "0"));
                return cut;
            }
            case SlideTransitionKind.Dissolve: return new XElement(P + "dissolve");
            case SlideTransitionKind.Circle: return new XElement(P + "circle");
            case SlideTransitionKind.Diamond: return new XElement(P + "diamond");
            case SlideTransitionKind.Newsflash: return new XElement(P + "newsflash");
            case SlideTransitionKind.Plus: return new XElement(P + "plus");
            case SlideTransitionKind.Random: return new XElement(P + "random");
            case SlideTransitionKind.Wedge: return new XElement(P + "wedge");
            case SlideTransitionKind.Push: return new XElement(P + "push", new XAttribute("dir", ToSideDirection(direction, "l")));
            case SlideTransitionKind.Wipe: return new XElement(P + "wipe", new XAttribute("dir", ToSideDirection(direction, "r")));
            case SlideTransitionKind.Cover: return BuildEightDirectionElement("cover", direction);
            case SlideTransitionKind.Pull: return BuildEightDirectionElement("pull", direction);
            case SlideTransitionKind.Blinds: return new XElement(P + "blinds", new XAttribute("dir", ToOrientationDirection(direction, "horz")));
            case SlideTransitionKind.Checker: return new XElement(P + "checker", new XAttribute("dir", ToOrientationDirection(direction, "horz")));
            case SlideTransitionKind.Comb: return new XElement(P + "comb", new XAttribute("dir", ToOrientationDirection(direction, "horz")));
            case SlideTransitionKind.RandomBar: return new XElement(P + "randomBar", new XAttribute("dir", ToOrientationDirection(direction, "horz")));
            case SlideTransitionKind.Split:
            {
                var split = new XElement(P + "split");
                if (direction is SlideTransitionDirection.Horizontal or SlideTransitionDirection.Vertical)
                    split.Add(new XAttribute("orient", direction == SlideTransitionDirection.Vertical ? "vert" : "horz"));
                if (direction is SlideTransitionDirection.In or SlideTransitionDirection.Out)
                    split.Add(new XAttribute("dir", direction == SlideTransitionDirection.In ? "in" : "out"));
                return split;
            }
            case SlideTransitionKind.Strips: return new XElement(P + "strips", new XAttribute("dir", ToCornerDirection(direction, "ld")));
            case SlideTransitionKind.Wheel: return new XElement(P + "wheel", new XAttribute("spokes", Math.Clamp(wheelSpokes ?? 4, 1, 8).ToString(CultureInfo.InvariantCulture)));
            case SlideTransitionKind.Zoom: return new XElement(P + "zoom", new XAttribute("dir", direction == SlideTransitionDirection.In ? "in" : "out"));
            default: return null;
        }
    }

    private static XElement BuildEightDirectionElement(string localName, SlideTransitionDirection direction)
    {
        string? dir = direction switch
        {
            SlideTransitionDirection.Left => "l",
            SlideTransitionDirection.Right => "r",
            SlideTransitionDirection.Up => "u",
            SlideTransitionDirection.Down => "d",
            SlideTransitionDirection.LeftUp => "lu",
            SlideTransitionDirection.RightUp => "ru",
            SlideTransitionDirection.LeftDown => "ld",
            SlideTransitionDirection.RightDown => "rd",
            _ => null
        };
        return dir is null ? new XElement(P + localName) : new XElement(P + localName, new XAttribute("dir", dir));
    }

    private static string ToSideDirection(SlideTransitionDirection dir, string fallback) => dir switch
    {
        SlideTransitionDirection.Left => "l",
        SlideTransitionDirection.Right => "r",
        SlideTransitionDirection.Up => "u",
        SlideTransitionDirection.Down => "d",
        _ => fallback
    };

    private static string ToLeftRightDirection(SlideTransitionDirection dir, string fallback) => dir switch
    {
        SlideTransitionDirection.Left => "l",
        SlideTransitionDirection.Right => "r",
        _ => fallback
    };

    private static string ToOrientationDirection(SlideTransitionDirection dir, string fallback) => dir switch
    {
        SlideTransitionDirection.Vertical => "vert",
        SlideTransitionDirection.Horizontal => "horz",
        _ => fallback
    };

    private static string ToCornerDirection(SlideTransitionDirection dir, string fallback) => dir switch
    {
        SlideTransitionDirection.LeftUp => "lu",
        SlideTransitionDirection.RightUp => "ru",
        SlideTransitionDirection.LeftDown => "ld",
        SlideTransitionDirection.RightDown => "rd",
        _ => fallback
    };
}
