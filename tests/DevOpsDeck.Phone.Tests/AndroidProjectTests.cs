using System.Text.RegularExpressions;

namespace DevOpsDeck.Phone.Tests;

/// <summary>
/// What the phone apps must keep, read from their files: the screens they share, and the Android and iPhone projects
/// around them, which are not in the solution, so nothing here compiles those two.
/// </summary>
public sealed partial class AndroidProjectTests
{
    private static readonly string _folder = Path.Combine(AppContext.BaseDirectory, "android");
    private static readonly string _screens = Path.Combine(AppContext.BaseDirectory, "phone-ui");

    /// <summary>What sends to a network by itself, shows a web page in the app or runs without it: whole words.</summary>
    private static readonly string[] _senders =
    [
        "HttpClient", "HttpClientHandler", "HttpMessageHandler", "HttpMessageInvoker", "SocketsHttpHandler", "AndroidMessageHandler", "AndroidClientHandler",
        "HttpWebRequest", "WebRequest", "WebClient", "HttpURLConnection", "HttpsURLConnection", "URLConnection", "OpenConnection", "OpenStream",
        "TcpClient", "TcpListener", "UdpClient", "Socket", "NetworkStream", "SslStream", "WebSocket", "ClientWebSocket", "QuicConnection", "SmtpClient", "Dns",
        @"Java\.Net", @"Javax\.Net", @"Android\.Net\.Http", @"System\.Net", "OkHttp", "Cronet",
        "WebView", "NSUrlSession", "NSUrlConnection", "NWConnection", "WKWebView", "SFSafariViewController", "OpenUrl", "DownloadManager", "JobScheduler", "JobService", "WorkManager", "AlarmManager", "NotificationManager", "StartService", "StartForegroundService", "BroadcastReceiver",
    ];

    /// <summary>What writes to Android's log, which others can read: whole words.</summary>
    private static readonly string[] _loggers =
        [@"Android\.Util\.Log", @"Log\s*\.\s*(Debug|Info|Warn|Error|Verbose|Wtf|WriteLine)", @"Console\s*\.\s*(Write|WriteLine|Error|Out)", @"(Debug|Trace)\s*\.\s*(Write\w*|Print|Trace\w*)", "LogToTrace", "FileAppLog", "NSLog", "OSLog"];

    /// <summary>The desktop files the project compiles in, as it names them.</summary>
    private static readonly string[] _linked =
    [
        "$(Design)/Markdown/*.cs",
        "$(Design)/Controls/MarkdownView.cs;$(Design)/Controls/MarkdownDetails.cs;$(Design)/Controls/LinkButton.cs;$(Design)/Controls/TextHighlights.cs",
        "$(Design)/Diagrams/DiagramCanvas.cs;$(Design)/Diagrams/DiagramPainter.cs;$(Design)/Diagrams/MarkdownView.Diagrams.cs",
    ];

    [Test]
    public async Task Its_code_was_found()
    {
        await Assert.That(Files("android").Count()).IsGreaterThan(8);
        await Assert.That(Files("phone-ui").Count()).IsGreaterThan(60);
        await Assert.That(Files("ios").Count()).IsGreaterThan(2);

        // Another file linked in has to be copied beside these, or nothing here would read it.
        var project = await File.ReadAllTextAsync(Path.Combine(_screens, "DevOpsDeck.PhoneUi.csproj"));
        await Assert.That(Compiled().Matches(project).Select(m => m.Groups[1].Value)).IsEquivalentTo(_linked);
        await Assert.That(Compiled().Matches(await File.ReadAllTextAsync(Path.Combine(_folder, "DevOpsDeck.Android.csproj")))).IsEmpty();
        await Assert.That(Compiled().Matches(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "ios", "DevOpsDeck.iOS.csproj")))).IsEmpty();
        await Assert.That(Files("android-linked").Select(f => f.Name)).Contains("MarkdownView.cs").And.Contains("MarkdownDetails.cs").And.Contains("LinkButton.cs");
        await Assert.That(Files("android-linked").Count()).IsGreaterThan(5);
    }

    /// <summary>The words are found when they are there, also inside a longer name's namespace.</summary>
    [Test]
    [Arguments("new SocketsHttpHandler()")]
    [Arguments("new Java.Net.URL(address).OpenStream()")]
    [Arguments("using System.Net.Http;")]
    [Arguments("var client = new global::System.Net.Http.HttpClient();")]
    [Arguments("NSUrlSession.SharedSession.CreateDataTask(address);")]
    [Arguments("UIApplication.SharedApplication.OpenUrl(address, new(), null);")]
    public async Task What_sends_is_known(string code) => await Assert.That(SendersIn(code)).IsNotEmpty();

    /// <summary>The compiler does not give them the client's types, so no screen can name one of its calls.</summary>
    [Test]
    [Arguments("phone-ui", "DevOpsDeck.PhoneUi", new[] { "DevOpsDeck.Core", "DevOpsDeck.Phone" })]
    [Arguments("android", "DevOpsDeck.Android", new[] { "DevOpsDeck.Core", "DevOpsDeck.Phone", "DevOpsDeck.PhoneUi", "DevOpsDeck.Phone.Fixtures" })]
    [Arguments("ios", "DevOpsDeck.iOS", new[] { "DevOpsDeck.Core", "DevOpsDeck.Phone", "DevOpsDeck.PhoneUi", "DevOpsDeck.Phone.Fixtures" })]
    public async Task It_does_not_reference_the_azure_devops_client(string folder, string name, string[] allowed)
    {
        var project = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, folder, $"{name}.csproj"));
        await Assert.That(project).Contains("<DisableTransitiveProjectReferences>true</DisableTransitiveProjectReferences>");
        await Assert.That(References().Matches(project).Select(m => m.Groups[1].Value)).IsEquivalentTo(allowed);
    }

    [Test]
    public async Task Only_the_fixture_build_of_the_android_app_has_invented_data()
    {
        var project = await File.ReadAllTextAsync(Path.Combine(_folder, "DevOpsDeck.Android.csproj"));
        await Assert.That(project.Split('\n').Single(l => l.Contains("DevOpsDeck.Phone.Fixtures.csproj", StringComparison.Ordinal))).Contains("Condition=\"'$(PhoneFixtures)' == 'true'\"");
        await Assert.That(project.Split('\n').Where(l => l.Contains("<AndroidAsset", StringComparison.Ordinal))).IsNotEmpty().And.All(l => l.Contains("Condition=\"'$(PhoneFixtures)' == 'true'\"", StringComparison.Ordinal));
    }

    [Test]
    public async Task Its_code_sends_nothing_and_runs_nothing_in_the_background()
    {
        // The one address the iPhone gives to iOS to open in the browser, which Android does with an intent.
        const string Browse = "UIApplication.SharedApplication.OpenUrl(url, new UIApplicationOpenUrlOptions(), opened =>";
        await Assert.That(Files("ios").Single(f => f.Name == "IosPhone.cs").Text.Split(Browse)).Count().IsEqualTo(2);
        foreach (var (name, text) in Sources())
        {
            await Assert.That(SendersIn(text.Replace(Browse, string.Empty, StringComparison.Ordinal))).IsEmpty().Because(name);
            await Assert.That(text).DoesNotContain("DevOpsDeck.AzureDevOps").Because(name);
        }
    }

    /// <summary>What starts a write: the buttons of a comment's screen, a state in the sheet, its question and Undo. By their names, so also as a delegate.</summary>
    [Test]
    public async Task Only_the_writing_screens_buttons_send()
    {
        var senders = Sources().SelectMany(s => s.Text.Split('\n').Where(l => Regex.IsMatch(l, @"\b(SendAsync|TapAsync|ConfirmAsync|Publishing\.Tap)\b")).Select(l => (Name: Path.GetFileName(s.Name), Line: l.Trim())));
        await Assert.That(senders).IsEquivalentTo(
        [
            ("ApprovalViews.cs", "Ui.Primary(_question.Verb, () => _ = _answers.ConfirmAsync(_question, AskAsync), _question.IsReady && !_answers.IsBusy, isDanger: !_question.Approves), cancel);"),
            ("CommentView.cs", "_ = _page.SendAsync();"),
            ("DeployViews.cs", "Ui.Primary(isSending ? \"Starting\" : $\"{_question.Verb} with {Host.App.Environment.Os.Proof}\", () => _ = _starts.ConfirmAsync(_question, AskAsync), _question.IsReady && !_starts.IsBusy, isDanger: true),"),
            ("TagViews.cs", "Ui.Primary(isSending ? \"Creating\" : $\"Create with {Host.App.Environment.Os.Proof}\", () => _ = page.ConfirmAsync(AskAsync), page.CanConfirm, isDanger: true),"),
            ("Shell.cs", "_ = states.TapAsync(undo);"),
            ("ThreadCard.cs", "var button = Ui.Flat(row, () => _ = _session.Likes.TapAsync(_page, _thread, _comment.Id), like.Name);"),
            ("ReactionViews.cs", "now = _canTap ? ReactionParts.Tappable(chip, () => _ = _session.Reactions.TapAsync(_page, _comment.Id, kind), spoken) : chip.Named(spoken);"),
            ("ReactionViews.cs", "_ = _session.Reactions.TapAsync(_page, _comment, kind);"),
            ("StateSheets.cs", "_ = _states.TapAsync(move);"),
            ("StateSheets.cs", "var confirm = Ui.Primary(move.Confirm, () => _ = states.ConfirmAsync(move));"),
            ("PullRequestWriteViews.cs", "void Set() => _ = session.AutoComplete.TapAsync(page, AutoCompleteChange.Set);"),
            ("PullRequestWriteViews.cs", "void Cancel() => _ = session.AutoComplete.TapAsync(page, AutoCompleteChange.Cancel);"),
            ("PullRequestWriteViews.cs", "FootButton.Publish publish => Ui.Primary(\"Publish\", () => session.Publishing.Tap(page), publish.IsOn),"),
            ("PullRequestWriteViews.cs", "void Approve() => _ = session.Votes.TapAsync(page, PullRequestVote.Approve);"),
            ("VoteViews.cs", "_ = _voting.TapAsync(_page, vote);"),
            ("PullRequestWriteViews.cs", "Ui.Primary(Question.Confirm, () => _ = _write.ConfirmAsync(Question, AskAsync), !_write.IsBusy && Question.IsReady,"),
        ]);
    }

    /// <summary>What an answer to an approval, an approval that can merge, and auto-complete wait for is Android's own question, about that and nothing else.</summary>
    [Test]
    [Arguments("ApprovalViews.cs", "AnswerQuestion")]
    [Arguments("PullRequestWriteViews.cs", "TQuestion")]
    [Arguments("DeployViews.cs", "DeployQuestion")]
    [Arguments("TagViews.cs", "TagQuestion")]
    public async Task What_deploys_or_merges_asks_who_it_is(string file, string question)
    {
        var text = Regex.Replace(Sources().Single(s => Path.GetFileName(s.Name) == file).Text, @"\s+", " ");
        await Assert.That(text).Contains(
            $"private static Task<bool> AskAsync({question} question) => Host.Device.Lock.AskAsync(question.PromptTitle, question.PromptText);");
        await Assert.That(Files("phone-ui").Count(s => s.Text.Contains("Lock.AskAsync(", StringComparison.Ordinal))).IsEqualTo(7);
    }

    /// <summary>What the screens ask is the system's own question on both, and anything but a real yes is no.</summary>
    [Test]
    public async Task Each_app_answers_who_it_is_by_the_system_or_not_at_all()
    {
        await Assert.That(Regex.Replace(Files("android").Single(f => f.Name == "AndroidPhone.cs").Text, @"\s+", " ")).Contains(
            "public Task<bool> AskAsync(string title, string? about = null) => MainActivity.Current is { } activity && Fingerprint.IsPossible(activity) ? Fingerprint.AskAsync(activity, title, about) : Task.FromResult(false);");
        await Assert.That(Files("android").Where(f => f.Text.Contains("Fingerprint.AskAsync(", StringComparison.Ordinal)).Select(f => f.Name)).IsEquivalentTo(["AndroidPhone.cs"]);

        var iphone = Regex.Replace(Files("ios").Single(f => f.Name == "IosPhone.cs").Text, @"\s+", " ");
        await Assert.That(iphone).Contains(
            "public Task<bool> AskAsync(string title, string? about = null) => IosLock.IsPossible ? IosLock.AskAsync(about is null ? title : $\"{title}: {about}\") : Task.FromResult(false);");
        var asks = Files("ios").Single(f => f.Name == "IosLock.cs").Text;
        await Assert.That(asks).Contains("context.EvaluatePolicy(LAPolicy.DeviceOwnerAuthentication, reason, (success, error) => said.TrySetResult(success && error is null));");
        await Assert.That(asks).Contains("return false;");
        await Assert.That(Files("ios").Where(f => f.Text.Contains("EvaluatePolicy(LAPolicy", StringComparison.Ordinal) && f.Name != "IosLock.cs" && !f.Text.Contains("CanEvaluatePolicy", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(Files("ios").Where(f => Regex.IsMatch(f.Text, @"FromResult\(true\)|Task<bool> AskAsync[^\n]*=>\s*true"))).IsEmpty();
    }

    /// <summary>Beside every button that sends a comment stands who is told of it.</summary>
    [Test]
    public async Task Only_the_two_apps_give_the_phone_and_ask_who_it_is()
    {
        // What the screens ask who it is with is given once, at the start, and nothing else can give another.
        var all = Sources().ToList();
        await Assert.That(Naming(all, "Host.Give(")).IsEquivalentTo(["AndroidPhone.cs", "Program.cs"]);
        await Assert.That(Naming(all, "IPhoneLock")).IsEquivalentTo(["AndroidPhone.cs", "Device.cs", "IosPhone.cs"]);
        await Assert.That(Files("phone-ui").Single(f => f.Name == "Device.cs").Text).Contains("=> _device ??= device;");
        await Assert.That(Naming(all, "_device =")).IsEmpty();

        static IEnumerable<string> Naming(List<(string Name, string Text)> files, string what) =>
            files.Where(f => f.Text.Contains(what, StringComparison.Ordinal)).Select(f => Path.GetFileName(f.Name));
    }

    [Test]
    public async Task A_build_that_takes_no_token_has_no_field_for_one()
    {
        await Assert.That(Files("ios").Single(f => f.Name == "IosPhone.cs").Text).Contains("public bool TakesToken => false;");
        await Assert.That(Files("android").Single(f => f.Name == "AndroidPhone.cs").Text).Contains("public bool TakesToken => true;");

        // Only the connect screen has a field for a token, and it leaves before it draws the address or the field.
        await Assert.That(Sources().Where(s => s.Text.Contains("TokenBox _", StringComparison.Ordinal)).Select(s => Path.GetFileName(s.Name)))
            .IsEquivalentTo(["ConnectView.cs"]);
        var draw = Regex.Replace(Body(App().Single(f => f.Name.EndsWith("ConnectView.cs", StringComparison.Ordinal)).Text, "    private void Draw()"), @"\s+", " ");
        var leaves = draw.IndexOf("if (!Host.Device.Texts.TakesToken && _flow.Step is ConnectStep.Address or ConnectStep.Token) {", StringComparison.Ordinal);
        await Assert.That(leaves).IsGreaterThan(0);
        await Assert.That(draw[leaves..draw.IndexOf("switch (_flow.Step)", StringComparison.Ordinal)]).Contains("_footer.Child = null; return;");
    }

    [Test]
    public async Task Who_is_told_stands_before_each_button_that_sends_a_comment()
    {
        var text = Regex.Replace(Sources().Single(s => Path.GetFileName(s.Name) == "CommentView.cs").Text, @"\s+", " ");
        var (told, again) = (text.IndexOf("If you send it again: {_page.Notified}", StringComparison.Ordinal), text.IndexOf("Ui.Secondary(\"Send again\", Send,", StringComparison.Ordinal));
        var (line, send) = (text.IndexOf("Markdown works. {_page.Notified}", StringComparison.Ordinal), text.IndexOf("Ui.Primary(SendWords, Send,", StringComparison.Ordinal));
        await Assert.That(told).IsGreaterThan(0).And.IsLessThan(again);
        await Assert.That(line).IsGreaterThan(again).And.IsLessThan(send);
    }

    /// <summary>
    /// Those lines run at a tap: each is in what a button does, which nothing else calls, and what a button does is called by its
    /// click. Moved out of there, a line fails here, also when it stays as it is.
    /// </summary>
    [Test]
    public async Task What_sends_is_what_a_button_does()
    {
        string Of(string name) => Regex.Replace(Sources().Single(s => Path.GetFileName(s.Name) == name).Text, @"\s+", " ");
        await Assert.That(Of("StateSheets.cs")).Contains(
            "return Ui.RowOf(grid, move is null ? $\"{name}, the status now\" : move.AsksFirst ? $\"{name}, asks first\" : name, () => { Close(); if (move is not null) { _ = _states.TapAsync(move); } });");
        foreach (var (name, handler, begins, buttons) in new[]
        {
            ("Shell.cs", "Undo", "private void Undo() { var undo = _undo;", new[] { "Ui.Flat(Ui.Text(\"Undo\", colour: \"Text.Accent\", bold: true), Undo, \"Undo\")" }),
            ("CommentView.cs", "Send", "private void Send() { HideKeyboard();", ["Ui.Secondary(\"Send again\", Send,", "Ui.Primary(SendWords, Send,"]),
        })
        {
            var text = Of(name);
            await Assert.That(text).Contains(begins);
            foreach (var button in buttons)
            {
                await Assert.That(text).Contains(button);
            }

            // By its name alone, not one of something else (States.Undo), a word on the screen or in a remark.
            var code = Regex.Replace(Regex.Replace(Sources().Single(s => Path.GetFileName(s.Name) == name).Text, @"//.*", string.Empty), "\"[^\"]*\"", string.Empty);
            await Assert.That(Regex.Count(code, $@"(?<![\w.]){handler}\b")).IsEqualTo(buttons.Length + 1).Because(name);
        }

        // The controls: what they are given goes from one to the other, and is run by a click only.
        await Assert.That(Regex.Matches(Of("Ui.cs"), @"[^;{}]*\b(run|tap|action)(\?\.Invoke)?\([^;]*;").Select(m => m.Value.Trim())).IsEquivalentTo(["button.Click += (_, _) => run();"]);
    }

    [Test]
    [Arguments("Android.Util.Log.Debug(Tag, token);")]
    [Arguments("using Android.Util; Log.Info(Tag, token);")]
    [Arguments("using Log = Android.Util.Log;")]
    [Arguments("Foundation.NSLog(token);")]
    [Arguments("Console.WriteLine(token);")]
    [Arguments("System.Diagnostics.Debug.WriteLine(token);")]
    public async Task What_logs_is_known(string code) => await Assert.That(LoggersIn(code)).IsNotEmpty();

    [Test]
    public async Task Its_code_logs_nothing()
    {
        foreach (var (name, text) in Sources())
        {
            await Assert.That(LoggersIn(text)).IsEmpty().Because(name);
        }
    }

    /// <summary>
    /// Another app can start its one screen, with nothing that it reads, and the activity without a screen that takes links
    /// (docs/agents/android.md, "Links"), by these filters. No other part of it.
    /// </summary>
    [Test]
    public async Task Other_apps_reach_its_screen_and_what_takes_links_only()
    {
        foreach (var (name, text) in App())
        {
            await Assert.That(Regex.IsMatch(text, @"\b(ContentProvider|IntentService|Debuggable)\b")).IsFalse().Because(name);
            await Assert.That(text.Contains("IntentFilter", StringComparison.Ordinal)).IsEqualTo(name == "LinkActivity.cs").Because(name);
        }

        var exported = App().SelectMany(f => Regex.Matches(f.Text, @"\bExported\s*=\s*\w+").Select(m => (f.Name, m.Value)));
        await Assert.That(exported).IsEquivalentTo([("MainActivity.cs", "Exported = true"), ("LinkActivity.cs", "Exported = true")]);
        await Assert.That(App().Sum(f => Regex.Count(f.Text, @"\[Activity\b"))).IsEqualTo(2);

        var link = App().Single(f => f.Name == "LinkActivity.cs").Text;
        await Assert.That(Squeezed(link[link.IndexOf("[Activity(", StringComparison.Ordinal)..link.IndexOf("public sealed class", StringComparison.Ordinal)])).IsEqualTo(Squeezed("""
            [Activity(Name = "io.github.spaceogre.devopsdeck.LinkActivity", Exported = true, NoHistory = true, ExcludeFromRecents = true,
                TaskAffinity = "", Theme = "@android:style/Theme.NoDisplay")]
            [IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeType = "text/plain")]
            [IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
                DataScheme = "https", DataHosts = ["dev.azure.com", "*.visualstudio.com"],
                DataPathAdvancedPatterns =
                [
                    "/_workitems/edit/.*", "/[^/]+/_workitems/edit/.*", "/[^/]+/[^/]+/_workitems/edit/.*",
                    "/_git/[^/]+/pullrequest/.*", "/[^/]+/_git/[^/]+/pullrequest/.*", "/[^/]+/[^/]+/_git/[^/]+/pullrequest/.*",
                    "/_git/[^/]+", "/[^/]+/_git/[^/]+", "/[^/]+/[^/]+/_git/[^/]+",
                    "/_build/results", "/[^/]+/_build/results", "/[^/]+/[^/]+/_build/results",
                    "/_wiki/wikis/.*", "/[^/]+/_wiki/wikis/.*", "/[^/]+/[^/]+/_wiki/wikis/.*",
                ])]
            """));

        var manifest = await File.ReadAllTextAsync(Path.Combine(_folder, "Properties", "AndroidManifest.xml"));
        foreach (var part in new[] { "intent-filter", "android:exported", "android:debuggable", "<activity", "<service", "<receiver", "<provider" })
        {
            await Assert.That(manifest).DoesNotContain(part);
        }

        await Assert.That(await File.ReadAllTextAsync(Path.Combine(_folder, "DevOpsDeck.Android.csproj"))).DoesNotContain("Debuggable");
    }

    /// <summary>
    /// The activity that takes links hands over what the app's state recognised, never the address: the main activity is
    /// started with the launcher's own intent, and reads none. What the app does not show goes to the browser by its name.
    /// </summary>
    [Test]
    public async Task A_link_goes_no_further_than_the_activity_that_takes_it()
    {
        var link = App().Single(f => f.Name == "LinkActivity.cs").Text;
        await Assert.That(link).Contains("links.Receive(Text(isShared), isShared, Browser.IsFrom(this))").And.Contains("GetLaunchIntentForPackage(PackageName!) is { } app")
            .And.Contains("            StartActivity(app);");
        await Assert.That(Regex.Count(link, @"StartActivity\(")).IsEqualTo(1);
        await Assert.That(Regex.IsMatch(link, @"SetContentView|PutExtra|SetData|SetResult|Session|Navigation")).IsFalse();

        foreach (var (name, text) in App().Where(f => f.Name != "LinkActivity.cs"))
        {
            await Assert.That(Regex.IsMatch(text, @"\bIntent!?\??\s*\.\s*(Data|DataString|Extras|Get\w+)|\bintent\b\??\s*\.")).IsFalse().Because(name);
        }

        await Assert.That(App().Single(f => f.Name == "Browser.cs").Text).Contains(".SetPackage(browser)");
        await Assert.That(Body(App().Single(f => f.Name == "MainActivity.cs").Text, "internal bool OpenInBrowser(Uri address)"))
            .Contains("if (Phone.Links.LinkScreens.IsAzureDevOps(address))").And.Contains("return Browser.Open(this, address);");
    }

    /// <summary>
    /// No screen is made, and so none is read, before there is a connection to show and the app is in front: that is when a link
    /// that started the app is on top (<c>PhoneLinksTests</c>), and My work under it is not made.
    /// </summary>
    [Test]
    public async Task No_screen_is_made_before_a_link_is_on_top()
    {
        var show = Body(App().Single(f => f.Name == "Shell.cs").Text, "private void ShowTop()");
        await Assert.That(show).Contains(
            "if (_front is not null || _app.Session is not { } session || !ReferenceEquals(_shown, session) || _app.IsAway && _views.Count == 0)");
        await Assert.That(show.IndexOf("return;", StringComparison.Ordinal)).IsLessThan(show.IndexOf("Shown(i);", StringComparison.Ordinal));
    }

    /// <summary>
    /// The tabs of the Code place are drawn again when a repository or a wiki is found or gone, and a tap means the tab that was drawn:
    /// by its number it could be one that is not there any more, which ended the app.
    /// </summary>
    [Test]
    public async Task The_tabs_of_the_code_place_follow_what_is_in_it()
    {
        var wiki = WikiView();
        await Assert.That(App().Single(f => f.Name.EndsWith("WikiViews.cs", StringComparison.Ordinal)).Text).DoesNotContain("place.Tabs[");
        foreach (var draw in new[] { Body(wiki, "    private void Draw()"), Body(App().Single(f => f.Name.EndsWith("CodeView.cs", StringComparison.Ordinal)).Text, "    private void Draw()") })
        {
            await Assert.That(draw).Contains("_tabs.Child = Part(\"tabs\", [.. tabs], ");
        }

        await Assert.That(Body(wiki, "    internal WikiView(")).Contains("session.CodePlace.Changed += Draw;");
    }

    /// <summary>Another wiki empties what is looked for, and so the box that says it.</summary>
    [Test]
    public async Task The_box_of_find_a_page_says_what_is_looked_for() =>
        await Assert.That(Body(WikiView(), "    private void Draw()")).Contains("_box.Text = _page.Filter;");

    /// <summary>The lines that keep a token on the screen from staying anywhere else.</summary>
    [Test]
    public async Task The_token_step_stays_protected()
    {
        var activity = App().Single(f => f.Name == "MainActivity.cs").Text;
        await Assert.That(activity).Contains("        base.OnCreate(null);");
        await Assert.That(activity).DoesNotContain("base.OnCreate(savedInstanceState)");
        await Assert.That(activity).Contains("        content.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;");
        await Assert.That(Body(activity, "private void FollowSettings()")).Contains("        var isHidden = Host.App.BlocksScreenshots;")
            .And.Contains("        if (isHidden)").And.Contains("            Window!.AddFlags(WindowManagerFlags.Secure);")
            .And.Contains("        SetRecentsScreenshotEnabled(!isHidden && !settings.AskFingerprint);");
        await Assert.That(Regex.Count(activity, @"ClearFlags\(")).IsEqualTo(1);
        await Assert.That(Body(activity, "protected override void OnCreate(")).Contains("        FollowSettings();").And.Contains("        Host.App.Changed += FollowSettings;");
        await Assert.That(Body(activity, "protected override void OnPause()")).Contains("        Left();");
        await Assert.That(Body(activity, "protected override void OnStop()")).Contains("        Left();");
        await Assert.That(Body(activity, "public override void OnWindowFocusChanged(")).Contains("        else if (!hasFocus && !IsInMultiWindowMode && !Fingerprint.IsAsking)\n        {\n            Left();");
        await Assert.That(Body(activity, "private void Left()")).Contains("        if (!IsChangingConfigurations)").And.Contains("            Host.App.Left();");
        await Assert.That(App().Single(f => f.Name == "KeystoreKeys.cs").Text).Contains("            .SetUnlockedDeviceRequired(true)");
    }

    /// <summary>What closes the app: covered when it leaves, decided before anything is read again, and asked by the phone's own clock.</summary>
    [Test]
    public async Task The_lock_stays_closed_until_it_is_decided()
    {
        var activity = App().Single(f => f.Name == "MainActivity.cs").Text.ReplaceLineEndings("\n");
        await Assert.That(Body(activity, "protected override void OnCreate(")).Contains("        if (AndroidHost.WasStarted && !_isMadeAnew)\n        {\n            Host.App.OpenedAnew();")
            .And.Contains("        FollowCover();").And.Contains("        Host.App.Changed += FollowCover;");
        var resumed = Body(activity, "protected override void OnResume()");
        await Assert.That(resumed.IndexOf("Host.App.Returned();", StringComparison.Ordinal)).IsPositive().And.IsLessThan(resumed.IndexOf("Shell.Current?.Resumed();", StringComparison.Ordinal));
        await Assert.That(activity).Contains("IsCoverNeeded => Host.App.IsCovered || Shell.Current is not { HasContent: true };");

        // The lock is what is shown when nothing else is named, and only Android's answer opens it.
        await Assert.That(App().Single(f => f.Name == "Shell.cs").Text).Contains("Front(_app.Front switch").And.Contains("_ => _front as LockView ?? new LockView(_app),");
        await Assert.That(App().Single(f => Path.GetFileName(f.Name) == "LockView.cs").Text).Contains("_app.UnlockAsync(() => Host.Device.Lock.AskAsync(");
        await Assert.That(App().Single(f => Path.GetFileName(f.Name) == "Protection.cs").Text).Contains("app.TurnLockOnAsync(() => Host.Device.Lock.AskAsync(");

        var state = App().Single(f => f.Name == "PhoneState.cs").Text;
        await Assert.That(state).Contains("SystemClock.ElapsedRealtime()").And.Contains("GetLastAuthenticationTime(").And.Contains("IsKeyguardLocked").And.Contains("!power.IsInteractive");
        await Assert.That(Regex.IsMatch(state, @"DateTime|TimeProvider|CurrentTimeMillis")).IsFalse();
        await Assert.That(Regex.Count(await File.ReadAllTextAsync(Path.Combine(_folder, "Host.cs")), @"\bMoment = PhoneState\.Now\b")).IsEqualTo(2);
    }

    /// <summary>Android's own start picture is a file of its own: it has the design's colours and the drawing the app goes on with.</summary>
    [Test]
    public async Task The_start_picture_is_the_apps_own()
    {
        var resources = Path.Combine(_folder, "Resources");
        var panels = Regex.Matches(await File.ReadAllTextAsync(Path.Combine(_folder, "Tokens.axaml")), @"x:Key=""Surface\.Panel"" Color=""(#\w+)""").Select(m => m.Groups[1].Value);
        List<string> colours = [];
        foreach (var folder in new[] { "values-night", "values" })
        {
            colours.Add(Regex.Match(await File.ReadAllTextAsync(Path.Combine(resources, folder, "colours.xml")), @"name=""surface"">(#\w+)<").Groups[1].Value);
        }

        await Assert.That(colours).IsEquivalentTo(panels);
        var app = await File.ReadAllTextAsync(Path.Combine(_screens, "App.axaml"));
        var drawn = Regex.Matches(await File.ReadAllTextAsync(Path.Combine(resources, "drawable", "start.xml")), @"pathData=""([^""]+)""").Select(m => m.Groups[1].Value).ToList();
        await Assert.That(drawn.Count).IsEqualTo(4);
        await Assert.That(drawn.Where(d => !app.Contains(d, StringComparison.Ordinal))).IsEmpty();
    }

    /// <summary>Its id for good: with another one Android has another app, beside this one and without its token and lists.</summary>
    [Test]
    public async Task Its_id_is_the_permanent_one()
    {
        const string Id = "io.github.spaceogre.devopsdeck";
        var project = await File.ReadAllTextAsync(Path.Combine(_folder, "DevOpsDeck.Android.csproj"));
        await Assert.That(Regex.Matches(project, "<ApplicationId>(.*)</ApplicationId>").Select(m => m.Groups[1].Value)).IsEquivalentTo([Id, $"{Id}.fixtures", $"{Id}.trial"]);
        var fixtures = project[project.IndexOf("<PropertyGroup Condition=\"'$(PhoneFixtures)' == 'true'\">", StringComparison.Ordinal)..];
        await Assert.That(fixtures[..fixtures.IndexOf("</PropertyGroup>", StringComparison.Ordinal)]).Contains($"<ApplicationId>{Id}.fixtures</ApplicationId>");
        var trial = project[project.IndexOf("<PropertyGroup Condition=\"'$(PhoneTrial)' == 'true' And '$(PhoneFixtures)' != 'true'\">", StringComparison.Ordinal)..];
        await Assert.That(trial[..trial.IndexOf("</PropertyGroup>", StringComparison.Ordinal)]).Contains($"<ApplicationId>{Id}.trial</ApplicationId>");
        await Assert.That(App().Single(f => f.Name == "MainActivity.cs").Text).Contains($"[Activity(Name = \"{Id}.MainActivity\"");

        // The one it had before is nowhere, and the manifest names none.
        const string Before = "org.devops" + "deck";
        var manifest = await File.ReadAllTextAsync(Path.Combine(_folder, "Properties", "AndroidManifest.xml"));
        await Assert.That(App().Select(f => f.Text).Append(project).Append(manifest).Where(t => t.Contains(Before, StringComparison.OrdinalIgnoreCase))).IsEmpty();
        await Assert.That(manifest).DoesNotContain("package=");
    }

    /// <summary>
    /// Only the app that was released looks for new versions: not a fixture build and not a trial, whatever they are built with.
    /// Its download is a tap that hands the file to the browser, so that the app fetches and installs nothing.
    /// </summary>
    [Test]
    public async Task Only_a_released_app_looks_for_new_versions_and_the_browser_fetches_them()
    {
        var project = await File.ReadAllTextAsync(Path.Combine(_folder, "DevOpsDeck.Android.csproj"));
        await Assert.That(Regex.Count(project, "Include=\"ReleaseBuild\"")).IsEqualTo(1);
        await Assert.That(project).Contains("<ItemGroup Condition=\"'$(ReleaseBuild)' == 'true' And '$(PhoneTrial)' != 'true' And '$(PhoneFixtures)' != 'true'\">");

        var downloads = App().Where(f => f.Text.Contains(".Download)", StringComparison.Ordinal)).Select(f => Path.GetFileName(f.Name));
        await Assert.That(downloads).IsEquivalentTo(["AboutView.cs"]);
        await Assert.That(App().Single(f => Path.GetFileName(f.Name) == "AboutView.cs").Text)
            .Contains("Ui.Primary(PhoneUpdateWords.Download, () => _shell.DownloadInBrowser(offer.Download))");
        await Assert.That(App().Select(f => f.Text).Where(t => t.Contains("PackageInstaller", StringComparison.Ordinal) || t.Contains("DownloadManager", StringComparison.Ordinal))).IsEmpty();
    }

    /// <summary>On 12 to 14 a key tied to an unlocked phone does not work as it should (docs/agents/android.md, "The token").</summary>
    [Test]
    public async Task It_needs_Android_15()
    {
        var project = await File.ReadAllTextAsync(Path.Combine(_folder, "DevOpsDeck.Android.csproj"));
        await Assert.That(project).Contains("<SupportedOSPlatformVersion>35</SupportedOSPlatformVersion>");
        await Assert.That(Regex.Count(project, "<SupportedOSPlatformVersion")).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(_folder, "Properties", "AndroidManifest.xml"))).DoesNotContain("uses-sdk");
    }

    [Test]
    public async Task Nothing_of_it_is_backed_up_and_it_asks_for_the_network_and_the_fingerprint_only()
    {
        var manifest = await File.ReadAllTextAsync(Path.Combine(_folder, "Properties", "AndroidManifest.xml"));
        await Assert.That(manifest).Contains("android:allowBackup=\"false\"");
        await Assert.That(manifest).Contains("android:dataExtractionRules=\"@xml/data_extraction_rules\"");
        await Assert.That(manifest).Contains("android:usesCleartextTraffic=\"false\"");
        await Assert.That(manifest).DoesNotContain("uses-permission");

        // With one it could trust a certificate authority that the user or a company installed; without one it does not.
        await Assert.That(manifest).DoesNotContain("networkSecurityConfig");
        var asked = Sources().SelectMany(s => Permissions().Matches(s.Text).Select(m => m.Groups[1].Value));
        await Assert.That(asked).IsEquivalentTo(["Internet", "UseBiometric"]);
    }

    /// <summary>
    /// The one image that the person chooses in Android's own picker: it asks for no permission (<see cref="Permissions"/> above),
    /// and nothing of the app looks through the photos or uses the camera.
    /// </summary>
    [Test]
    public async Task Photos_are_chosen_in_Androids_own_picker()
    {
        var activity = App().Single(f => f.Name == "MainActivity.cs").Text;
        await Assert.That(Body(activity, "internal void ChooseImage(Phone.CommentScreen screen)")).Contains("new Intent(Android.Provider.MediaStore.ActionPickImages)");
        foreach (var (name, text) in App())
        {
            await Assert.That(Regex.Count(text, @"\bMediaStore\b")).IsEqualTo(name == "MainActivity.cs" ? 1 : 0).Because(name);
            await Assert.That(Regex.IsMatch(text, @"\b(ActionImageCapture|CameraManager|CameraX|ActionGetContent|TakePersistableUriPermission|ReadMedia\w*)\b")).IsFalse().Because(name);
        }

        // It is said from the moment it was chosen, before anything of it is read.
        await Assert.That(Body(activity, "protected override async void OnActivityResult(int requestCode, Result resultCode, Intent? data)"))
            .Contains("Host.App.ChooseImage(ends => Read(files, file, Phone.PhoneApp.MaxImageFile + 1, ends));");

        // It is made ready for the text without whole photos in memory, in both builds.
        await Assert.That(Regex.Count(App().Single(f => f.Name == "Host.cs").Text, "MakeSmaller = PhotoScaler.Run")).IsEqualTo(2);
        await Assert.That(App().Single(f => f.Name == "PhotoScaler.cs").Text).Contains("decoder.SetTargetSize(").And.DoesNotContain("BitmapFactory");
    }

    /// <summary>
    /// A symbol or emoji font asked for by name is remembered as missing, and then every → or 🎉 is an empty box: the desktop's list of emoji fonts and
    /// MarkView's of symbol fonts are both replaced, and the app names no other.
    /// </summary>
    [Test]
    public async Task No_symbol_or_emoji_font_is_asked_for_by_name()
    {
        await Assert.That(App().Single(f => f.Name.EndsWith("PhoneType.cs", StringComparison.Ordinal)).Text).Contains("app.Resources[\"Font.Emoji\"] = FontFamily.Default;");
        var styles = Regex.Replace(await File.ReadAllTextAsync(Path.Combine(_screens, "MarkdownStyles.axaml")), "<!--.*?-->", string.Empty, RegexOptions.Singleline);
        await Assert.That(Regex.Replace(styles, @"\s+", " ")).Contains(
            "MarkdownTheme.axaml\" /> <Style Selector=\"TextBlock.markdown-task-list\"> <Setter Property=\"FontFamily\" Value=\"{DynamicResource Font.Ui}\" /> </Style>");
        var named = App().SelectMany(f => Regex.Matches(f.Text, @"\bnew FontFamily\(([^)]*)\)|\bFontFamily \w+ = new\(([^)]*)\)").Select(m => m.Groups[1].Value + m.Groups[2].Value));
        await Assert.That(named.Distinct()).IsEquivalentTo(["\"monospace\"", "\"avares://Avalonia.Fonts.Inter/Assets#Inter, $Default\""]);
    }

    // Without its remarks and its line breaks.
    private static string Squeezed(string code) => Regex.Replace(Regex.Replace(code, "//.*", string.Empty), @"\s+", string.Empty);

    private static IEnumerable<string> SendersIn(string text) => _senders.Where(s => Regex.IsMatch(text, $@"\b{s}\b"));

    private static IEnumerable<string> LoggersIn(string text) => _loggers.Where(l => Regex.IsMatch(text, $@"\b{l}\b"));

    // A member's text, to the brace that closes it.
    // The tab alone: each view of its file has a Draw.
    private static string WikiView()
    {
        var views = App().Single(f => f.Name.EndsWith("WikiViews.cs", StringComparison.Ordinal)).Text;
        var start = views.IndexOf("internal sealed class WikiView ", StringComparison.Ordinal);
        return views[start..views.IndexOf("internal sealed class WikiSheetView ", start, StringComparison.Ordinal)];
    }

    private static string Body(string text, string start)
    {
        var body = text.ReplaceLineEndings("\n").Split(start) is [_, var rest] ? rest : throw new InvalidOperationException($"Not there once: {start}");
        return body[..body.IndexOf("\n    }", StringComparison.Ordinal)];
    }

    // The Android app: its own files and the screens.
    private static IEnumerable<(string Name, string Text)> App() => Files("android").Concat(Files("phone-ui"));

    // All that a phone app is compiled from, the desktop's files among it.
    private static IEnumerable<(string Name, string Text)> Sources() => App().Concat(Files("android-linked")).Concat(Files("ios"));

    private static IEnumerable<(string Name, string Text)> Files(string folder)
    {
        var root = Path.Combine(AppContext.BaseDirectory, folder);
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Select(f => (Path.GetRelativePath(root, f), File.ReadAllText(f)));
    }

    [GeneratedRegex(@"<Compile Include=""([^""]+)""")]
    private static partial Regex Compiled();

    [GeneratedRegex(@"<ProjectReference Include=""[^""]*/([^/""]+)\.csproj""")]
    private static partial Regex References();

    [GeneratedRegex(@"UsesPermission\(Android\.Manifest\.Permission\.(\w+)\)")]
    private static partial Regex Permissions();
}
