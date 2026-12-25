import importlib.util, json, tempfile, unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('build_skill_planner_web', ROOT / 'scripts' / 'build_skill_planner_web.py')
builder = importlib.util.module_from_spec(spec)
spec.loader.exec_module(builder)


class SkillPlannerWebTests(unittest.TestCase):
    def test_build_is_complete_and_uses_only_its_own_files(self):
        with tempfile.TemporaryDirectory() as folder:
            target = Path(folder) / 'site'
            builder.build(target)
            builder.build(target)  # A second build replaces the first one.
            page = (target / 'index.html').read_text(encoding='utf-8')
            for name in ('css/app.css', 'css/tabs.css', 'css/site.css', 'js/main.js', 'js/worker.js', 'daevanion-board-view.js',
                         'data/catalog.json', 'data/skill-info.json', 'data/top-players.json', 'data/texts.en.json', 'soulcrest.png'):
                self.assertTrue((target / name).stat().st_size > 0, name)
            self.assertNotIn('="/', page)
            self.assertNotIn('README.md', [f.name for f in target.rglob('*')])
            for script in (target / 'js').glob('*.js'):
                text = script.read_text(encoding='utf-8').replace('https://aion2.gaming.tools/', '').replace('https://aion2data.com/', '').replace('https://github.com/NewAge-BD/Soulcrest', '')
                self.assertNotRegex(text, r'https?://', script.name)
            self.assertIn('https://aion2.gaming.tools/', (target / 'js' / 'main.js').read_text(encoding='utf-8'))
            stigma = json.loads((target / 'data' / 'stigma-skills.json').read_text(encoding='utf-8'))
            source = json.loads((ROOT / 'data' / 'combat' / 'stigma-skills.json').read_text(encoding='utf-8'))
            self.assertEqual(list(source['skills']), [str(skill['id']) for skill in stigma['skills']])
            self.assertTrue(all((target / skill['icon']).stat().st_size > 0 for skill in stigma['skills']))
            texts = json.loads((target / 'data' / 'texts.en.json').read_text(encoding='utf-8'))
            self.assertEqual('Next level', texts['Nächste Stufe'])

    def test_foreign_folder_is_not_cleared(self):
        with tempfile.TemporaryDirectory() as folder:
            (Path(folder) / 'mine.txt').write_text('keep', encoding='utf-8')
            with self.assertRaises(SystemExit):
                builder.build(Path(folder))
            self.assertTrue((Path(folder) / 'mine.txt').exists())


if __name__ == '__main__':
    unittest.main()
