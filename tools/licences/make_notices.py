"""Writes THIRD-PARTY-NOTICES.md: every package that ships in the desktop app, its licence and the licence texts.

Run from the repository root after a restore, when a package is added, removed or upgraded:
    dotnet restore DevOpsDeck.slnx
    python tools/licences/make_notices.py

The list comes from src/DevOpsDeck.App/obj/project.assets.json: a package ships when it puts an assembly or a native
library for Windows or macOS into the app. The licence comes from the package's nuspec and the texts from the files in the
package (NuGet's cache). Some packages name their licence but carry no text: those texts are in tools/licences/texts/, taken
from each project's repository at the commit its nuspec names (Inter: the commit in the font's own version text; the
grammars: the manifests inside TextMateSharp.Grammars and the repositories they name). After an upgrade, look at the new
package for changed notices before you run this. ThirdPartyNoticesTests fails when a shipped package is not in the list."""
import json
import os
import re
import sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
TEXTS = os.path.join(ROOT, 'tools', 'licences', 'texts')
RIDS = {'win', 'win-x64', 'osx', 'osx-arm64'}
RUNTIME_PACK = 'microsoft.netcore.app.runtime.nativeaot.'

# Heading, the packages it covers (a name, or a prefix ending in *), what they carry inside, and the texts: a file name in
# texts/, or "package:<id>/<file>" for a file of the package itself.
GROUPS = [
    ('Avalonia', ['Avalonia', 'Avalonia.*'], 'The user interface. Its notices name the projects whose code it holds.',
     ['avalonia.txt', 'avalonia-notice.txt']),
    ('ANGLE', ['Avalonia.Angle.Windows.Natives'], 'Google\'s ANGLE (`av_libglesv2.dll`), built by the Avalonia project.',
     ['package:Avalonia.Angle.Windows.Natives/LICENSE']),
    ('Inter', [], 'The typeface inside `Avalonia.Fonts.Inter`, under the SIL Open Font License 1.1.', ['inter.txt']),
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


def ships(package):
    managed = [f for f in package.get('runtime', {}) if not f.endswith('_._')]
    native = [f for f, about in package.get('runtimeTargets', {}).items() if about['rid'] in RIDS and not f.endswith('_._')]
    return bool(managed or native)


def shipped(assets):
    target = next(v for k, v in assets['targets'].items() if '/' not in k)
    return sorted((k.split('/') for k, p in target.items() if p['type'] == 'package' and ships(p)),
                  key=lambda k: k[0].lower())


def covers(pattern, name):
    return name.startswith(pattern[:-1]) if pattern.endswith('*') else name == pattern


def group_of(name):
    """The group that names the package itself wins over one that covers it with a prefix."""
    exact = [g for g in GROUPS if name in g[1]]
    found = exact or [g for g in GROUPS if any(covers(p, name) for p in g[1])]
    if not found:
        sys.exit('No licence group covers %s: add it to GROUPS in tools/licences/make_notices.py.' % name)
    return found[0]


def anchor(title):
    return re.sub(r'[^\w\- ]', '', title.lower()).replace(' ', '-')


def read(path):
    with open(path, encoding='utf-8-sig', newline=None) as f:
        return f.read().strip('\n')


class Cache:
    def __init__(self, folders, packages):
        self.folders, self.versions = list(folders), {name: version for name, version in packages}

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
            packs = [p for p in os.listdir(folder) if p.startswith(RUNTIME_PACK)]
            for pack in packs:
                versions = sorted(os.listdir(os.path.join(folder, pack)), key=lambda v: [int(n) for n in re.findall(r'\d+', v)])
                return os.path.join(folder, pack, versions[-1])
        sys.exit('The Native AOT runtime pack is not in the NuGet cache: publish the app once.')

    def text(self, source):
        kind, _, rest = source.partition(':')
        if kind == 'package':
            name, _, file = rest.partition('/')
            return read(os.path.join(self.folder(name), file))
        if kind == 'runtime':
            return read(os.path.join(self.runtime_pack(), rest))
        return read(os.path.join(TEXTS, source))


def document(packages, cache):
    lines = ['# Third-party notices', '',
             'DevOpsDeck itself is under the [MIT licence](LICENSE). The app you download also holds the work of others, '
             'listed here with their licences. A package is listed also when the compiler leaves most of it out.', '',
             'Written by `tools/licences/make_notices.py` from the packages themselves: do not edit it by hand. The '
             'Android app is not part of the download and has more packages of its own.', '',
             '| Package | Version | Licence | Text |', '|---|---|---|---|']
    for name, version in packages:
        title = group_of(name)[0]
        lines.append('| %s | %s | %s | [%s](#%s) |' % (name, version, cache.licence(name), title, anchor(title)))
    lines.append('| .NET runtime | 11.0 | MIT | [.NET](#%s) |' % anchor('.NET'))
    for title, _, about, texts in GROUPS:
        lines += ['', '## ' + title, '']
        if about:
            lines += [about, '']
        for source in texts:
            lines += ['~~~~text', cache.text(source), '~~~~', '']
        lines.pop()
    return '\n'.join(line for line in lines) + '\n'


def main():
    path = os.path.join(ROOT, 'src', 'DevOpsDeck.App', 'obj', 'project.assets.json')
    with open(path, encoding='utf-8') as f:
        assets = json.load(f)
    packages = shipped(assets)
    text = document(packages, Cache(assets['packageFolders'], packages))
    with open(os.path.join(ROOT, 'THIRD-PARTY-NOTICES.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(text)
    print('%d packages, %d KB' % (len(packages), len(text.encode('utf-8')) // 1024))


if __name__ == '__main__':
    main()
