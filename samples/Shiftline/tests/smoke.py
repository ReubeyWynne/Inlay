"""Exercise a demo week on a disposable Shiftline database."""
from html.parser import HTMLParser
from urllib.request import Request, urlopen
from urllib.parse import urlencode
from urllib.error import HTTPError

origin = "http://localhost:5098"
week = "2031-02-03"

class Forms(HTMLParser):
    def __init__(self):
        super().__init__()
        self.rows = []

    def handle_starttag(self, tag, attrs):
        attributes = dict(attrs)
        if tag == 'form':
            self.rows.append({})
        if tag == 'input' and 'name' in attributes:
            self.rows[-1][attributes['name']] = attributes['value']

def read():
    page = Forms()
    page.feed(urlopen(origin + "/?week=" + week).read().decode())
    assert len(page.rows) == 63
    return page.rows[0]

def edit(row, expected):
    request = Request(origin + "/edit", urlencode(row).encode(), {"Origin": origin})
    try:
        with urlopen(request) as response:
            assert response.status == expected
    except HTTPError as error:
        if error.code != expected:
            raise

before = read()
edit(dict(before, required=-1), 400)
updated = dict(before, available=str((int(before['available']) + 1) % 1000))
edit(updated, 200)
edit(before, 409)
after = read()
assert after['available'] == updated['available']
assert int(after['revision']) == int(before['revision']) + 1
edit(dict(after, available=before['available']), 200)
print("Saved, reloaded, rejected stale edit and restored original staffing")
