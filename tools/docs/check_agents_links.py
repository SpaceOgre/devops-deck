"""Checks the agent guides' relative links: every link from AGENTS.md and docs/agents/*.md to a Markdown file must name
a file that exists, and its #anchor a heading in that file (GitHub's rule: lower case, punctuation dropped, spaces to
dashes, a repeated heading gets -1, -2, ...). Run from the repository root: python tools/docs/check_agents_links.py
Exit code 0 when every link resolves, 1 otherwise (each broken link printed as file:line)."""
import os
import re
import sys

LINK = re.compile(r'\[[^\]]*\]\(([^)\s]+)\)')


def anchors(path):
    seen, result, in_code = {}, set(), False
    for line in open(path, encoding='utf-8'):
        if line.startswith('```'):
            in_code = not in_code
        if in_code:
            continue
        m = re.match(r'^#{1,6} (.*?)\s*$', line)
        if not m:
            continue
        a = re.sub(r'[^\w\- ]', '', m.group(1).strip().lower()).replace(' ', '-')
        n = seen.get(a, 0)
        seen[a] = n + 1
        result.add(a if n == 0 else '%s-%d' % (a, n))
    return result


def main():
    files = ['AGENTS.md'] + sorted(os.path.join('docs', 'agents', f) for f in os.listdir(os.path.join('docs', 'agents'))
                                   if f.endswith('.md'))
    cache, broken, count = {}, 0, 0
    for f in files:
        in_code = False
        for n, line in enumerate(open(f, encoding='utf-8'), 1):
            if line.startswith('```'):
                in_code = not in_code
            if in_code:
                continue
            for m in LINK.finditer(re.sub(r'`[^`]*`', '', line)):
                href = m.group(1)
                if re.match(r'^[a-z]+:', href):
                    continue
                path, _, anchor = href.partition('#')
                target = os.path.normpath(os.path.join(os.path.dirname(f), path)) if path else f
                count += 1
                if not os.path.exists(target):
                    print('%s:%d: no file %s' % (f, n, href))
                    broken += 1
                    continue
                if anchor and target.endswith('.md'):
                    if target not in cache:
                        cache[target] = anchors(target)
                    if anchor not in cache[target]:
                        print('%s:%d: no heading #%s in %s' % (f, n, anchor, target))
                        broken += 1
    print('%d links checked, %d broken' % (count, broken))
    return 1 if broken else 0


if __name__ == '__main__':
    sys.exit(main())
