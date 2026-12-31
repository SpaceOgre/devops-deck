"""Writes THIRD-PARTY-NOTICES.md (the desktop app), THIRD-PARTY-NOTICES-PHONE.md (the Android app) and
THIRD-PARTY-NOTICES-IPHONE.md (the iPhone app): every package that ships, its licence and the licence texts. Each app holds
its own file and shows it in About; they are three files because the apps ship different packages.

Run from the repository root after a restore, when a package is added, removed or upgraded:
    dotnet restore DevOpsDeck.slnx
    dotnet restore src/DevOpsDeck.Android
    python tools/licences/make_notices.py

The second restore needs the Android workload. Without its result only the desktop's file is written, and the script says
so.

The iPhone's file can only be written on a Mac, after a build of src/DevOpsDeck.iOS for a phone: `--iphone` writes that one
alone. .github/workflows/iphone.yml does so and keeps the file as the run's artifact iphone-notices, to be committed when
it differs. Every package with an assembly or a native library for iOS is listed, also what the compiler leaves out.

The list comes from each app's obj/project.assets.json: a package ships when it puts an assembly or a native library for
Windows or macOS into the app. The phone's is what the APK holds: a package counts when the newest Release build's trimmed
assemblies have one of its own or it brings a native library for Android, and every Xamarin package counts, as their Java
code is not looked into. So the phone's file needs that build (docs/agents/android.md). The licence comes from the package's nuspec and the texts from the files in the
package (NuGet's cache). Some packages name their licence but carry no text: those texts are in tools/licences/texts/, taken
from each project's repository at the commit its nuspec names (Inter: the commit in the font's own version text; the
grammars: the manifests inside TextMateSharp.Grammars and the repositories they name). After an upgrade, look at the new
package for changed notices before you run this. ThirdPartyNoticesTests fails when a shipped package is not in the list."""
import glob
import json
import os
import re
import shutil
import sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
TEXTS = os.path.join(ROOT, 'tools', 'licences', 'texts')
RIDS = {'win', 'win-x64', 'osx', 'osx-arm64'}
RUNTIME_PACK = 'microsoft.netcore.app.runtime.nativeaot.'
PHONE_PACK = 'microsoft.netcore.app.runtime.android-'
# The Android workload's own runtime, under dotnet's packs folder: it is not a NuGet package.
ANDROID_RUNTIME = 'Microsoft.Android.Runtime.CoreCLR.'
IPHONE_PACK = 'microsoft.netcore.app.runtime.nativeaot.ios'
# The iOS workload's own assembly and native code, under dotnet's packs folder.
IOS_RUNTIME = 'Microsoft.iOS.Runtime.ios-arm64'

# Heading, the packages it covers (a name, or a prefix ending in *), what they carry inside, and the texts: a file name in
# texts/, or "package:<id>/<file>" for a file of the package itself.
GROUPS = [
    ('Avalonia', ['Avalonia', 'Avalonia.*'], 'The user interface. Its notices name the projects whose code it holds.',
     ['avalonia.txt', 'avalonia-notice.txt']),
    ('ANGLE', ['Avalonia.Angle.Windows.Natives'], 'Google\'s ANGLE (`av_libglesv2.dll`), built by the Avalonia project.',
     ['package:Avalonia.Angle.Windows.Natives/LICENSE']),
    ('Inter', [], 'The typeface inside `Avalonia.Fonts.Inter`, under the SIL Open Font License 1.1.', ['inter.txt']),
    ('Clarity icons', [], 'The shape of the hand that holds a dragged row, from VMware\'s Clarity icons.', ['clarity.txt']),
    ('SkiaSharp and HarfBuzzSharp', ['SkiaSharp', 'SkiaSharp.*', 'HarfBuzzSharp', 'HarfBuzzSharp.*'],
     'Drawing and text shaping: Skia (`libSkiaSharp`) and HarfBuzz (`libHarfBuzzSharp`) with the libraries built into '
     'them. The second text is their own list; it also names parts that are used only to build or test them.',
     ['package:SkiaSharp/LICENSE.txt', 'package:SkiaSharp.NativeAssets.Win32/THIRD-PARTY-NOTICES.txt']),
    ('CommunityToolkit.Mvvm', ['CommunityToolkit.Mvvm'], '',
     ['package:CommunityToolkit.Mvvm/License.md', 'package:CommunityToolkit.Mvvm/ThirdPartyNotices.txt']),
    ('Markdig', ['Markdig'], 'The Markdown parser.', ['markdig.txt']),
    ('MarkView', ['MarkView.*'], 'Draws Markdown.', ['markview.txt']),
    ('Mermaider', ['Mermaider', 'Sugiyama'], 'Places the parts of Mermaid diagrams. The second text is its own list: dagre, whose code it holds.',
     ['mermaider.txt', 'package:Sugiyama/THIRD-PARTY-NOTICES.md']),
    ('MicroCom', ['MicroCom.Runtime'], '', ['microcom.txt']),
    ('TextMateSharp', ['TextMateSharp', 'TextMateSharp.Grammars'], 'The colours of code.', ['textmatesharp.txt']),
    ('TextMate grammars and themes', [], 'Inside `TextMateSharp.Grammars`. Only the ones the app ships are listed.',
     ['grammars.txt']),
    ('GregsEx', ['GregsEx'], 'The regular expressions of the grammars, with tables made from Oniguruma\'s data.',
     ['gregsex.txt', 'package:GregsEx/licenses/THIRD-PARTY-NOTICES.txt']),
    ('SQLitePCLRaw', ['SQLitePCLRaw.*'], '', ['sqlitepclraw.txt', 'sqlitepclraw-notice.txt']),
    ('SQLite', ['SQLite'], 'The database engine (`e_sqlite3`).', ['package:SQLite/LICENSE.txt']),
    ('Tmds.DBus', ['Tmds.DBus.Protocol'], '', ['tmds-dbus.txt']),
    ('.NET', ['Microsoft.Data.Sqlite.Core', 'Microsoft.Extensions.ObjectPool'], 'The .NET runtime and libraries, compiled into the '
     'app, Microsoft.Data.Sqlite and Microsoft.Extensions.ObjectPool.', ['runtime:LICENSE.TXT', 'runtime:THIRD-PARTY-NOTICES.TXT']),
]

# What the phone apps do not have.
DESKTOP_ONLY = {'ANGLE', 'Clarity icons'}

# What only the phone ships, or ships another file of. A title that is in GROUPS takes its place.
ANDROID_LIBRARIES = 'AndroidX, Kotlin and Java libraries'
PHONE_GROUPS = [
    ('SkiaSharp and HarfBuzzSharp', ['SkiaSharp', 'SkiaSharp.*', 'HarfBuzzSharp', 'HarfBuzzSharp.*'],
     'Drawing and text shaping: Skia (`libSkiaSharp`) and HarfBuzz (`libHarfBuzzSharp`) with the libraries built into '
     'them. The second text is their own list; it also names parts that are used only to build or test them.',
     ['package:SkiaSharp/LICENSE.txt', 'package:SkiaSharp.NativeAssets.Android/THIRD-PARTY-NOTICES.txt']),
    (ANDROID_LIBRARIES, ['Xamarin.*'],
     'The Java and Kotlin code of Android\'s libraries, under the Apache License 2.0, with Microsoft\'s .NET bindings for '
     'them, under the MIT licence. The texts after the first are the packages\' own notices: those that are the same are '
     'given once.', ['package:Xamarin.AndroidX.Core/LICENSE.md', 'notices:Xamarin.*/THIRD-PARTY-NOTICES.txt']),
    ('.NET', ['Microsoft.Data.Sqlite.Core', 'Microsoft.Extensions.ObjectPool'], 'The .NET runtime and libraries, and '
     'Microsoft.Data.Sqlite and Microsoft.Extensions.ObjectPool.', ['runtime:LICENSE.TXT', 'runtime:THIRD-PARTY-NOTICES.TXT']),
    ('.NET for Android', [], 'What the Android workload adds to the app.',
     ['android:LICENSE.TXT', 'android:THIRD-PARTY-NOTICES.TXT']),
]


IPHONE_GROUPS = [
    ('SkiaSharp and HarfBuzzSharp', ['SkiaSharp', 'SkiaSharp.*', 'HarfBuzzSharp', 'HarfBuzzSharp.*'],
     'Drawing and text shaping: Skia (`libSkiaSharp`) and HarfBuzz (`libHarfBuzzSharp`) with the libraries built into '
     'them. The second text is their own list; it also names parts that are used only to build or test them.',
     ['package:SkiaSharp/LICENSE.txt', 'package:SkiaSharp.NativeAssets.iOS/THIRD-PARTY-NOTICES.txt']),
    ('.NET', ['Microsoft.Data.Sqlite.Core', 'Microsoft.Extensions.ObjectPool'], 'The .NET runtime and libraries, compiled '
     'into the app, Microsoft.Data.Sqlite and Microsoft.Extensions.ObjectPool.',
     ['runtime:LICENSE.TXT', 'runtime:THIRD-PARTY-NOTICES.TXT']),
    ('.NET for iOS', [], 'What the iOS workload adds to the app.', ['ios:']),
]


def with_own(own):
    mine = {g[0]: g for g in own}
    groups = [mine.pop(g[0], g) for g in GROUPS if g[0] not in DESKTOP_ONLY]
    return groups + list(mine.values())


def ships(package):
    managed = [f for f in package.get('runtime', {}) if not f.endswith('_._')]
    native = [f for f, about in package.get('runtimeTargets', {}).items() if about['rid'] in RIDS and not f.endswith('_._')]
    return bool(managed or native)


def ships_on_android(name, package, built):
    managed = [f for f in package.get('runtime', {}) if f.split('/')[-1] in built]
    native = [f for f in package.get('native', {}) if f.startswith('runtimes/android')]
    native += [f for f, about in package.get('runtimeTargets', {}).items() if about['rid'].startswith('android')]
    return name.startswith('Xamarin.') or bool(managed or native)


# The assemblies a Release build of the phone app keeps after trimming: what goes into the APK. The newest such build of
# any processor or kind; None when there is none.
def built_assemblies():
    found = glob.glob(os.path.join(ROOT, 'src', 'DevOpsDeck.Android', 'obj', '**', 'Release', '*', '*', 'linked'), recursive=True)
    if not found:
        return None
    return {f for f in os.listdir(max(found, key=os.path.getmtime)) if f.endswith('.dll')}


def shipped(assets, built=None):
    phone = built is not None
    # The phone's native libraries are listed under its processor's target; the desktop's under the one without.
    target = next(v for k, v in assets['targets'].items() if ('/' in k) == phone)
    found = (k.split('/') for k, p in target.items()
             if p['type'] == 'package' and (ships_on_android(k.split('/')[0], p, built) if phone else ships(p)))
    return sorted(found, key=lambda k: k[0].lower())


def covers(pattern, name):
    return name.startswith(pattern[:-1]) if pattern.endswith('*') else name == pattern


def group_of(name, groups):
    """The group that names the package itself wins over one that covers it with a prefix."""
    exact = [g for g in groups if name in g[1]]
    found = exact or [g for g in groups if any(covers(p, name) for p in g[1])]
    if not found:
        sys.exit('No licence group covers %s: add it to GROUPS in tools/licences/make_notices.py.' % name)
    return found[0]


def anchor(title):
    return re.sub(r'[^\w\- ]', '', title.lower()).replace(' ', '-')


def read(path):
    with open(path, encoding='utf-8-sig', newline=None) as f:
        return f.read().strip('\n')


def newest(folder):
    return sorted(os.listdir(folder), key=lambda v: [int(n) for n in re.findall(r'\d+', v)])[-1]


class Cache:
    def __init__(self, folders, packages, pack=RUNTIME_PACK):
        self.folders, self.versions = list(folders), {name: version for name, version in packages}
        self.pack = pack

    def folder(self, name, version=None):
        for folder in self.folders:
            path = os.path.join(folder, name.lower(), (version or self.versions[name]).lower())
            if os.path.isdir(path):
                return path
        sys.exit('%s is not in the NuGet cache: restore first.' % name)

    def licence(self, name):
        nuspec = read(os.path.join(self.folder(name), name.lower() + '.nuspec'))
        kind, value = re.search(r'<license type="(\w+)">(.*?)</license>', nuspec).groups()
        return value if kind == 'expression' else 'its own text'

    def runtime_pack(self):
        for folder in self.folders:
            packs = sorted(p for p in os.listdir(folder) if p.startswith(self.pack))
            for pack in packs:
                return os.path.join(folder, pack, newest(os.path.join(folder, pack)))
        sys.exit('The runtime pack %s* is not in the NuGet cache: publish or build the app once.' % self.pack)

    def android_pack(self):
        dotnet = shutil.which('dotnet')
        packs = os.path.join(os.path.dirname(os.path.realpath(dotnet)), 'packs') if dotnet else ''
        found = sorted(p for p in os.listdir(packs) if p.startswith(ANDROID_RUNTIME) and p.endswith('.android-arm64'))
        if not found:
            sys.exit('%s* is not in %s: install the Android workload.' % (ANDROID_RUNTIME, packs))
        return os.path.join(packs, found[-1], newest(os.path.join(packs, found[-1])))

    # Each text once, of all the packages with the prefix.
    def notices(self, pattern, file):
        texts = []
        for name in sorted(self.versions):
            if covers(pattern, name):
                text = read(os.path.join(self.folder(name), file))
                if text not in texts:
                    texts.append(text)
        return texts

    # Every licence and notice file of the iOS workload's runtime pack, whatever it is called there.
    def ios_texts(self):
        dotnet = shutil.which('dotnet')
        packs = os.path.join(os.path.dirname(os.path.realpath(dotnet)), 'packs') if dotnet else ''
        found = sorted(p for p in os.listdir(packs) if p.startswith(IOS_RUNTIME)) if os.path.isdir(packs) else []
        if not found:
            sys.exit('%s* is not in %s: install the iOS workload.' % (IOS_RUNTIME, packs))
        pack = os.path.join(packs, found[-1], newest(os.path.join(packs, found[-1])))
        files = sorted(f for f in glob.glob(os.path.join(pack, '**', '*'), recursive=True)
                       if os.path.isfile(f) and re.match(r'(licen[cs]e|third.?party.?notices)', os.path.basename(f), re.I))
        if not files:
            sys.exit('No licence file in %s: it holds %s.' % (pack, ', '.join(sorted(os.listdir(pack)))))
        return [read(f) for f in files]

    def texts(self, source):
        kind, _, rest = source.partition(':')
        if kind == 'ios':
            return self.ios_texts()
        if kind == 'notices':
            pattern, _, file = rest.partition('/')
            return self.notices(pattern, file)
        return [self.text(source)]

    def text(self, source):
        kind, _, rest = source.partition(':')
        if kind == 'package':
            name, _, file = rest.partition('/')
            return read(os.path.join(self.folder(name), file))
        if kind == 'runtime':
            return read(os.path.join(self.runtime_pack(), rest))
        if kind == 'android':
            return read(os.path.join(self.android_pack(), rest))
        return read(os.path.join(TEXTS, source))


def document(packages, cache, groups, about_app):
    lines = ['# Third-party notices', ''] + about_app + ['',
             '| Package | Version | Licence | Text |', '|---|---|---|---|']
    for name, version in packages:
        title = group_of(name, groups)[0]
        lines.append('| %s | %s | %s | [%s](#%s) |' % (name, version, cache.licence(name), title, anchor(title)))
    lines.append('| .NET runtime | 11.0 | MIT | [.NET](#%s) |' % anchor('.NET'))
    covered = {group_of(name, groups)[0] for name, _ in packages}
    for title, patterns, about, texts in groups:
        # A heading for packages that none of the list has; one without patterns (a font, grammars) is there by itself.
        if patterns and title not in covered:
            continue
        lines += ['', '## ' + title, '']
        if about:
            lines += [about, '']
        for source in texts:
            for text in cache.texts(source):
                lines += ['~~~~text', text, '~~~~', '']
        lines.pop()
    return '\n'.join(line for line in lines) + '\n'


DESKTOP_ABOUT = [
    'DevOpsDeck itself is under the [MIT licence](LICENSE). The app you download also holds the work of others, listed here '
    'with their licences. A package is listed also when the compiler leaves most of it out.', '',
    'Written by `tools/licences/make_notices.py` from the packages themselves: do not edit it by hand. The Android app has '
    'more packages of its own, in [its own notices](THIRD-PARTY-NOTICES-PHONE.md).']

PHONE_ABOUT = [
    'DevOpsDeck itself is under the [MIT licence](LICENSE). The Android app also holds the work of others, listed here with '
    'their licences. A package with .NET code is listed when the build kept an assembly or a native library of it, also '
    'when it left most of it out. The packages of Android\'s own libraries are all listed: their Java code is not looked '
    'into.', '',
    'Written by `tools/licences/make_notices.py` from the packages themselves: do not edit it by hand.']


IPHONE_ABOUT = [
    'DevOpsDeck itself is under the [MIT licence](LICENSE). The iPhone app also holds the work of others, listed here with '
    'their licences. A package is listed also when the compiler leaves most of it out.', '',
    'Written by `tools/licences/make_notices.py` from the packages themselves: do not edit it by hand.']


def shipped_on_iphone(assets):
    target = next((v for k, v in assets['targets'].items() if k.endswith('/ios-arm64')), None)
    if target is None:
        sys.exit('Build src/DevOpsDeck.iOS for ios-arm64 first.')

    def ships_here(name, package):
        files = list(package.get('runtime', {})) + list(package.get('native', {}))
        files += [f for f, about in package.get('runtimeTargets', {}).items() if about['rid'].startswith('ios')]
        return name.endswith('.iOS') or any(not f.endswith('_._') for f in files)

    found = (k.split('/') for k, p in target.items() if p['type'] == 'package' and ships_here(k.split('/')[0], p))
    return sorted(found, key=lambda k: k[0].lower())


def write_iphone(assets):
    packages = shipped_on_iphone(assets)
    cache = Cache(assets['packageFolders'], packages, IPHONE_PACK)
    write('THIRD-PARTY-NOTICES-IPHONE.md', document(packages, cache, with_own(IPHONE_GROUPS), IPHONE_ABOUT), len(packages))


def assets_of(project):
    path = os.path.join(ROOT, 'src', project, 'obj', 'project.assets.json')
    if not os.path.isfile(path):
        return None
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def write(name, text, count):
    with open(os.path.join(ROOT, name), 'w', encoding='utf-8', newline='\n') as f:
        f.write(text)
    print('%s: %d packages, %d KB' % (name, count, len(text.encode('utf-8')) // 1024))


def main():
    if '--iphone' in sys.argv[1:]:
        write_iphone(assets_of('DevOpsDeck.iOS') or sys.exit('Build src/DevOpsDeck.iOS first, on a Mac.'))
        return

    assets = assets_of('DevOpsDeck.App') or sys.exit('Restore first: dotnet restore DevOpsDeck.slnx')
    packages = shipped(assets)
    write('THIRD-PARTY-NOTICES.md', document(packages, Cache(assets['packageFolders'], packages), GROUPS, DESKTOP_ABOUT), len(packages))

    assets = assets_of('DevOpsDeck.Android')
    if not assets or not any('/android-' in k for k in assets['targets']):
        print('THIRD-PARTY-NOTICES-PHONE.md is NOT written: run `dotnet restore src/DevOpsDeck.Android` first.')
        return
    built = built_assemblies()
    if built is None:
        print('THIRD-PARTY-NOTICES-PHONE.md is NOT written: build the Release APK first (docs/agents/android.md).')
        return
    packages = shipped(assets, built)
    cache = Cache(assets['packageFolders'], packages, PHONE_PACK)
    write('THIRD-PARTY-NOTICES-PHONE.md', document(packages, cache, with_own(PHONE_GROUPS), PHONE_ABOUT), len(packages))


if __name__ == '__main__':
    main()
