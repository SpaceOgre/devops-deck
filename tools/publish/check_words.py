"""Checks that nothing about to be pushed holds a word of a private list. Everything here is public at once.

    python tools/publish/check_words.py <list> [--since origin/main]

It reads what is committed, not the working folder: every file of HEAD, every version of a file in the commits that
--since does not have (a word taken out again in a later commit is still pushed), and those commits' messages and authors.
No file may be named *.local.* either.

The list is private, so it is a file outside the repository, and a hit is named by its line in that file, never by the
word. One entry a line, found anywhere and ignoring case; "re:" in front makes it a regular expression, which minds case
("re:\\bAbc\\b"); an empty line and one starting with # are skipped. Text drawn in a picture is not read: look at it.

Exit code 0 when nothing was found, 1 otherwise. Tests: python -m unittest discover tools/publish"""
import argparse
import os
import re
import subprocess
import sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))


class Refused(Exception):
    pass


def git(root, *arguments):
    # The bytes Git holds, whatever this machine's line ending settings are.
    run = subprocess.run(['git', '-C', root, '-c', 'core.autocrlf=false', '-c', 'core.eol=lf', *arguments],
                         capture_output=True)
    if run.returncode != 0:
        raise Refused('git %s: %s' % (arguments[0], run.stderr.decode('utf-8', 'replace').strip()))
    return run.stdout


def is_under(path, folder):
    path, folder = (os.path.normcase(os.path.realpath(p)) for p in (path, folder))
    return path == folder or path.startswith(folder + os.sep)


def read_words(path, root):
    """(line in the file, pattern) of each entry."""
    if is_under(path, root):
        raise Refused('The list of words is inside the repository. Keep it outside: it must never be committed.')
    with open(path, encoding='utf-8-sig') as f:
        lines = [(n, line.strip()) for n, line in enumerate(f, 1)]
    words = [(n, re.compile(line[3:]) if line.startswith('re:') else re.compile(re.escape(line), re.IGNORECASE))
             for n, line in lines if line and not line.startswith('#')]
    if not words:
        raise Refused('The list of words is empty.')
    return words


def text_of(data):
    """The text of a file, or None for one that is not text."""
    if data[:2] in (b'\xff\xfe', b'\xfe\xff'):
        return data.decode('utf-16', 'replace')
    return None if b'\0' in data else data.decode('utf-8', 'replace')


def find_words(files, words):
    """Where a word occurs, in a path or a text: "path:line: word 3"."""
    found = []
    for path, data in files:
        found += ['%s: word %d, in its name' % (path, n) for n, word in words if word.search(path)]
        text = text_of(data)
        if text is None:
            # Not text (a picture): its bytes are searched too, for a name in its metadata.
            raw = data.decode('latin-1')
            found += ['%s: word %d, in its bytes' % (path, n) for n, word in words
                      if len(word.pattern) > 5 and word.search(raw)]
            continue
        for number, line in enumerate(text.splitlines(), 1):
            found += ['%s:%d: word %d' % (path, number, n) for n, word in words if word.search(line)]
    return found


def find_local(paths):
    return ['%s: a local file' % p for p in paths if '.local.' in p.rsplit('/', 1)[-1].lower()]


def committed_files(root, since):
    """(path, bytes) of every file of HEAD and of every version of a file in the commits since does not have."""
    blobs = {}
    for entry in git(root, 'ls-tree', '-r', '-z', '--full-tree', 'HEAD').decode('utf-8').split('\0'):
        if entry and entry.split()[1] == 'blob':
            about, path = entry.split('\t', 1)
            blobs[about.split()[2], path] = None
    for line in git(root, 'rev-list', '--objects', since + '..HEAD').decode('utf-8').splitlines():
        name, _, path = line.partition(' ')
        if path:
            blobs[name, path] = None  # a folder too: its kind is known once it is read
    names = list(dict.fromkeys(name for name, _ in blobs))
    run = subprocess.run(['git', '-C', root, 'cat-file', '--batch'], input='\n'.join(names).encode() + b'\n', capture_output=True)
    if run.returncode != 0:
        raise Refused('git cat-file: %s' % run.stderr.decode('utf-8', 'replace').strip())
    held, at = {}, 0
    for name in names:
        end = run.stdout.index(b'\n', at)
        _, kind, size = run.stdout[at:end].split()
        if kind == b'blob':
            held[name] = run.stdout[end + 1:end + 1 + int(size)]
        at = end + 1 + int(size) + 1
    return [(path, held[name]) for name, path in blobs if name in held]


def commit_texts(root, since):
    """(name, text) of the author, the committer and the message of each commit since does not have."""
    texts = git(root, 'log', '-z', '--format=%h%n%an <%ae>, %cn <%ce>%n%B', since + '..HEAD').decode('utf-8', 'replace')
    return [('commit ' + t.partition('\n')[0], t.partition('\n')[2].encode('utf-8')) for t in texts.split('\0') if t.strip()]


def check(root, words_file, since):
    words = read_words(words_file, root)
    files = committed_files(root, since)
    found = find_words(files + commit_texts(root, since), words) + find_local(path for path, _ in files)
    return list(dict.fromkeys(found))


def main(arguments=None, root=ROOT):
    parser = argparse.ArgumentParser(description='Checks what is about to be pushed against a private list of words.')
    parser.add_argument('words', help='the list: a file outside the repository')
    parser.add_argument('--since', default='origin/main', help='what is pushed already (origin/main)')
    options = parser.parse_args(arguments)
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(errors='backslashreplace')  # a path the terminal cannot write
    try:
        found = check(root, options.words, options.since)
    except (Refused, OSError, re.error) as e:
        print('Refused: %s' % e)
        return 1
    for problem in found[:50]:
        print(problem)
    print('%d found: do not push.' % len(found) if found else 'No word of the list was found.')
    return 1 if found else 0


if __name__ == '__main__':
    sys.exit(main())
