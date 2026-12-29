namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>The type scale's keys (Tokens.axaml), with a phone's sizes behind them (<see cref="PhoneType"/>).</summary>
internal static class TextSize
{
    internal const string Small = "FontSize.Small";
    internal const string Base = "FontSize.Base";
    internal const string Large = "FontSize.Large";
    internal const string Heading = "FontSize.Heading";

    /// <summary>The app's name under its logo.</summary>
    internal const string Name = "FontSize.Phone.Name";

    /// <summary>A place's title, on one line.</summary>
    internal const string Place = "FontSize.Phone.Place";

    /// <summary>A work item's type and its number, in the bar over its page.</summary>
    internal const string Type = "FontSize.Phone.Type";
    internal const string Number = "FontSize.Phone.Number";

    /// <summary>The words of the bar at the bottom.</summary>
    internal const string InBar = "FontSize.Phone.InBar";
}

/// <summary>Sizes a finger needs, in Android's dp, beside the design's own tokens, which are a mouse's.</summary>
internal static class Sizes
{
    /// <summary>The least a finger hits.</summary>
    internal const double Touch = 48;

    /// <summary>From the screen's side to the content.</summary>
    internal const double Edge = 16;

    internal const double Gap = 8;
    internal const double SmallGap = 4;

    /// <summary>Between a row's icon and its text.</summary>
    internal const double IconGap = 12;

    internal const double Icon = 18;
    internal const double SmallIcon = 14;
    internal const double BarIcon = 20;

    /// <summary>The square behind the icon of a switch that is on.</summary>
    internal const double Lit = 40;
    internal const double Avatar = 22;

    /// <summary>The square with a project's two letters.</summary>
    internal const double ProjectSign = 34;

    /// <summary>The small picture of an image that goes with a comment.</summary>
    internal const double Picture = 48;

    /// <summary>A switch's height; it is twice as wide.</summary>
    internal const double Switch = 24;

    /// <summary>The sign on the one button of a screen.</summary>
    internal const double ButtonIcon = 24;

    /// <summary>The dot of an environment's own colour.</summary>
    internal const double Dot = 8;
    /// <summary>The least width of a fact's name, so that the facts under each other start at one line.</summary>
    internal const double FactName = 88;

    /// <summary>The same on the screen of a deployment, whose names are longer.</summary>
    internal const double DeployFactName = 108;
    internal const double Radius = 8;
    internal const double SmallRadius = 5;

    /// <summary>The most that words at the right of a row's name take from it.</summary>
    internal const double Beside = 130;

    /// <summary>The bar of places at the bottom.</summary>
    internal const double Places = 60;

    /// <summary>The least height of a text being written: a few lines.</summary>
    internal const double Writing = 130;

    /// <summary>A screen lower than this, as one that lies on its side over a keyboard, has no room for a list beside all else.</summary>
    internal const double Short = 380;

    /// <summary>What a field being written in needs above the keyboard, with its words: with less, all else on the screen scrolls away.</summary>
    internal const double FieldRoom = 220;

    /// <summary>A description this high or higher starts folded.</summary>
    internal const double Folded = 300;

    /// <summary>The widest text column on a tablet or a phone on its side.</summary>
    internal const double Reading = 720;

    /// <summary>The coloured edge of a box.</summary>
    internal const double BoxEdge = 3;

    /// <summary>The line under a chosen tab.</summary>
    internal const double TabLine = 2;

    /// <summary>Android's start picture, and the logo in the middle of it (Resources/drawable/start.xml).</summary>
    internal const double Start = 288;
    internal const double Logo = 128;

    /// <summary>The logo at the top of the About page.</summary>
    internal const double AboutLogo = 80;

    /// <summary>From the logo to the name's line, and that line's height for its text size.</summary>
    internal const double UnderLogo = 20;
    internal const double NameLine = 1.4;
}
