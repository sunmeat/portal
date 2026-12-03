import pathlib
import re

example = pathlib.Path('examples/QuickStart/Program.cs').read_text(encoding='utf-8')
for path in map(pathlib.Path, ('README.md', 'README.uk.md')):
    text = path.read_text(encoding='utf-8')
    assert re.findall(r'^\x60\x60\x60csharp\n(.*?)^\x60\x60\x60$', text, re.M | re.S) == [example], path
    prose = re.sub(r'^\x60\x60\x60[^\n]*\n.*?^\x60\x60\x60\s*$', '', text, flags=re.M | re.S)
    assert not re.search(r'</?[A-Za-z][A-Za-z0-9-]*(?:\s[^>]*)?>', re.sub(r'`[^`\n]*`', '', prose)), path
    links = re.findall(r'\]\(([^)]+)\)', prose)
    assert links and all(link.startswith('https://') for link in links), path
    for link in ('https://sunmeat.dev/support', 'https://www.patreon.com/sunmeat',
                 'https://send.monobank.ua/2YRyvEGWAn',
                 'https://raw.githubusercontent.com/sunmeat/portal/main/docs/portal.png'):
        assert link in links, (path, link)
    print(f'{path}: verified')

funding = pathlib.Path('.github/FUNDING.yml').read_text(encoding='utf-8')
assert funding.splitlines() == ['patreon: sunmeat', 'custom: https://send.monobank.ua/2YRyvEGWAn']
print('FUNDING.yml: verified')
