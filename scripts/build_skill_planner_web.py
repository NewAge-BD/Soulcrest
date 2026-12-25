"""Builds the standalone web version of the Skill Planner into artifacts/skill-planner-web.

The result is a folder of static files for any web server or subdirectory. Styles, images and English texts come
from the app, so both stay alike; the planner's own files are in web/skill-planner. No downloads.
The catalog itself is written by scripts/skill-planner-web (see web/skill-planner/README.md).
"""
import argparse, json, re, shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'web' / 'skill-planner'
APP = ROOT / 'src' / 'Soulcrest.App'
TARGET = ROOT / 'artifacts' / 'skill-planner-web'
MARKER = '.skill-planner-web'
STYLES = ('arcana.css', 'skill-planner.css', 'board-planner.css')
FRAMES = [f'daevanion/ut_fwindow_daevanion_node_{name}_sprite.png' for name in
          ('start', *(quality + state for quality in ('common', 'rare', 'legend', 'unique') for state in ('', '_disabled')))]
ICONS = ('planner.svg', 'gear.png', 'arcana.svg', 'daevanion.png', 'combat-score.png')


def app_rules(text):
    """The app's theme, shell and button rules without its other pages."""
    shell = text[:text.index('.tabs {')]
    buttons = '\n'.join(re.findall(r'^(?:button\.btn, \.btn|\.btn[^{]*) \{.*\}$', text, re.M))
    score = '\n'.join(line for line in text.splitlines() if '.cp-icon' in line and line.endswith('}'))
    boot = '.topbar .spacer { flex: 1; min-width: 0; }'
    return '\n'.join((shell.rstrip(), boot, buttons, score)) + '\n'


def tab_rules(text):
    # The one line with the tabs; the rules for small screens are the page's own.
    return next(line for line in text.splitlines() if line.startswith('.cw-tabs{')) + '\n'


def used_texts(scripts):
    english = json.loads((APP / 'Localization' / 'en.json').read_text(encoding='utf-8'))
    own = json.loads((SOURCE / 'texts.en.json').read_text(encoding='utf-8'))
    literals = {text for script in scripts for text in re.findall(r"'([^'\n]*)'", script.read_text(encoding='utf-8'))}
    return dict(sorted({**{key: english[key] for key in literals if key in english}, **own}.items()))


def stigma_skills():
    """The app's own table. A list keeps the order of the game, which JavaScript would lose with numbers as keys."""
    data = json.loads((ROOT / 'data' / 'combat' / 'stigma-skills.json').read_text(encoding='utf-8'))
    return {**data, 'skills': [{'id': int(id), **skill} for id, skill in data['skills'].items()]}


def assets(catalog):
    yield 'soulcrest.png'
    yield from FRAMES
    yield from (f'combat-icons/{name}' for name in ICONS)
    yield from (item['image'] for card in catalog['cards'] for item in card['sets'])
    yield from (f"skill-gear/{item[6]}.png" for item in catalog['items'])
    for job in catalog['classes']:
        yield f"class-icons/{job['id']}.png"
        yield from (skill['icon'] for skill in job['skills'])


def build(target):
    if target.exists():
        # Never clears a folder this script did not make.
        if any(target.iterdir()) and not (target / MARKER).exists():
            raise SystemExit(f'{target} is not empty and was not built by this script.')
        shutil.rmtree(target)
    shutil.copytree(SOURCE, target, ignore=shutil.ignore_patterns('README.md', 'texts.en.json'))
    (target / MARKER).write_text('', encoding='utf-8')
    web = APP / 'wwwroot'
    write = lambda name, text: (target / name).write_text(text, encoding='utf-8', newline='\n')
    write('css/app.css', app_rules((web / 'css' / 'app.css').read_text(encoding='utf-8')))
    write('css/tabs.css', tab_rules((web / 'combat-score-calculator.css').read_text(encoding='utf-8')))
    for name in STYLES:
        shutil.copyfile(web / 'css' / name, target / 'css' / name)
    shutil.copyfile(web / 'daevanion-board-view.js', target / 'daevanion-board-view.js')
    write('data/texts.en.json', json.dumps(used_texts(sorted((SOURCE / 'js').glob('*.js'))), ensure_ascii=False, separators=(',', ':')))
    catalog = json.loads((SOURCE / 'data' / 'catalog.json').read_text(encoding='utf-8'))
    stigma = stigma_skills()
    write('data/stigma-skills.json', json.dumps(stigma, ensure_ascii=False, separators=(',', ':')))
    for name in sorted({*assets(catalog), *(skill['icon'] for skill in stigma['skills'])}):
        file = target / name
        file.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(web / name, file)
    files = [f for f in target.rglob('*') if f.is_file()]
    print(f'{len(files)} files, {sum(f.stat().st_size for f in files) / 1e6:.1f} MB: {target}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('--output', type=Path, default=TARGET)
    build(parser.parse_args().output.resolve())
