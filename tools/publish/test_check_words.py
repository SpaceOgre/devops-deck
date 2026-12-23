"""Tests of check_words.py, with invented words: python -m unittest discover tools/publish"""
import contextlib
import io
import os
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import check_words  # noqa: E402


class Folder(unittest.TestCase):
    def setUp(self):
        self._temporary = tempfile.TemporaryDirectory(ignore_cleanup_errors=True)
        self.addCleanup(self._temporary.cleanup)
        self.root = os.path.join(self._temporary.name, 'repo')
        self.out = os.path.join(self._temporary.name, 'out')
        os.makedirs(self.root)

    def write(self, path, text, folder=None):
        full = os.path.join(folder or self.root, *path.split('/'))
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, 'wb') as f:
            f.write(text if isinstance(text, bytes) else text.encode('utf-8'))
        return full

    def words(self, text):
        return check_words.read_words(self.write('words.txt', text, self._temporary.name), self.root)

    def commit(self, message='x', author='Test'):
        for arguments in (['init', '-q'], ['add', '-A'],
                          ['-c', 'user.name=' + author, '-c', 'user.email=test@example.com', '-c', 'commit.gpgsign=false',
                           'commit', '-q', '-m', message]):
            subprocess.run(['git', '-C', self.root, '-c', 'core.autocrlf=false', *arguments], check=True, capture_output=True)


class Words(Folder):
    def test_a_word_is_found_in_a_text_and_in_a_path_ignoring_case(self):
        files = [('src/a.cs', b'line\nvar x = "deploy_KVITTRA";'), ('src/Kvittra.cs', b'nothing'), ('src/b.cs', b'fine')]
        self.assertEqual(['src/a.cs:2: word 2', 'src/Kvittra.cs: word 2, in its name'],
                         check_words.find_words(files, self.words('# invented\nkvittra\n')))

    def test_a_hit_never_shows_the_word(self):
        for hit in check_words.find_words([('a.txt', b'Kvittra AB')], self.words('kvittra')):
            self.assertNotIn('kvittra', hit.lower())

    def test_a_regular_expression_minds_case_and_word_ends(self):
        words = self.words('re:\\bBok\\b')
        self.assertEqual(['a:1: word 1'], check_words.find_words([('a', b'to Bok now')], words))
        self.assertEqual([], check_words.find_words([('a', b'Bokmark, bok')], words))

    def test_accents_and_utf_16_are_read(self):
        words = self.words('blåbär')
        self.assertEqual(1, len(check_words.find_words([('a', 'BLÅBÄR'.encode('utf-8'))], words)))
        self.assertEqual(1, len(check_words.find_words([('a', 'blåbär'.encode('utf-16'))], words)))

    def test_a_picture_s_bytes_are_searched(self):
        self.assertEqual(['a.png: word 1, in its bytes'],
                         check_words.find_words([('a.png', b'\x89PNG\0Author Kvittra')], self.words('kvittra')))

    def test_a_list_in_the_repository_or_an_empty_one_is_refused(self):
        with self.assertRaises(check_words.Refused):
            check_words.read_words(self.write('words.txt', 'kvittra'), self.root)
        with self.assertRaises(check_words.Refused):
            self.words('# only a comment\n\n')

    def test_local_files_are_found(self):
        self.assertEqual(['p/team.local.profile.json: a local file'],
                         check_words.find_local(['p/team.local.profile.json', 'src/Shared/Local.cs', 'a.localfolders/b.cs']))


class Pushed(Folder):
    def setUp(self):
        super().setUp()
        self.write('old.txt', 'old')
        self.commit()
        subprocess.run(['git', '-C', self.root, 'tag', 'pushed'], check=True)
        self.list = self.write('words.txt', 'kvittra\n', self._temporary.name)

    def found(self):
        return check_words.check(self.root, self.list, 'pushed')

    def test_nothing_is_found_in_a_clean_change(self):
        self.write('docs/new.txt', 'fine')
        self.commit()
        self.assertEqual([], self.found())

    def test_a_file_that_was_there_before_is_read_too(self):
        self.write('old.txt', 'kvittra')
        self.commit()
        subprocess.run(['git', '-C', self.root, 'tag', '-f', 'pushed'], check=True, capture_output=True)
        self.assertEqual(['old.txt:1: word 1'], self.found())

    def test_a_word_taken_out_again_in_a_later_commit_is_found(self):
        self.write('docs/räka.txt', 'fine\nKvittra')
        self.commit()
        self.write('docs/räka.txt', 'fine')
        self.commit()
        self.assertEqual(['docs/räka.txt:2: word 1'], self.found())

    def test_a_message_and_an_author_are_read(self):
        self.write('a.txt', 'a')
        self.commit('Fix\n\nAs at Kvittra')
        self.write('a.txt', 'b')
        self.commit(author='Kvittra')
        found = self.found()
        self.assertEqual(2, len(found))
        self.assertTrue(all(f.startswith('commit ') for f in found))

    def test_a_change_that_is_not_committed_is_not_read(self):
        self.write('old.txt', 'kvittra')
        self.assertEqual([], self.found())

    def test_the_exit_code_says_whether_to_push(self):
        with contextlib.redirect_stdout(io.StringIO()) as output:
            self.assertEqual(0, check_words.main([self.list, '--since', 'pushed'], self.root))
            self.write('a.local.json', '{}')
            self.commit()
            self.assertEqual(1, check_words.main([self.list, '--since', 'pushed'], self.root))
            self.assertEqual(1, check_words.main([self.list, '--since', 'no-such-branch'], self.root))
        self.assertIn('a.local.json: a local file', output.getvalue())


if __name__ == '__main__':
    unittest.main()
