"""Exercise a demo week on a disposable Shiftline database."""
import os
from concurrent.futures import ThreadPoolExecutor
from html.parser import HTMLParser
from urllib.request import Request, urlopen
from urllib.parse import urlencode
from urllib.error import HTTPError

origin = "http://localhost:5098"
week = os.getenv("SHIFTLINE_WEEK", "2031-02-03")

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
    edits = [row for row in page.rows if 'required' in row]
    assert len(edits) == 63
    return edits, [row for row in page.rows if 'source' in row]

def post(row, path):
    request = Request(origin + path, urlencode(row).encode(), {"Origin": origin})
    try:
        with urlopen(request) as response:
            return response.status
    except HTTPError as error:
        return error.code

def submit(row, expected, path="/edit"):
    assert post(row, path) == expected

rows, moves = read()
move = moves[0]

def pair(rows):
    def lookup(site):
        return next(row for row in rows if row['site'] == site and
                    row['role'] == move['role'] and row['day'] == move['day'])
    return lookup(move['source']), lookup(move['site'])

source, target = pair(rows)
submit(dict(target, required=-1), 400)
submit(dict(move, source=move['site']), 400, "/transfer")
with ThreadPoolExecutor(max_workers=2) as pool:
    responses = list(pool.map(post, [move, move], ["/transfer", "/transfer"]))
assert sorted(responses) == [200, 409], responses
submit(move, 409, "/transfer")
submit(target, 409)
after_source, after_target = pair(read()[0])
assert int(after_target['revision']) == int(target['revision']) + 1
assert int(after_target['available']) == int(target['available']) + 1
assert int(after_source['available']) == int(source['available']) - 1
submit(dict(after_source, available=source['available']), 200)
submit(dict(pair(read()[0])[1], available=target['available']), 200)
restored = pair(read()[0])
assert [row['available'] for row in restored] == [source['available'], target['available']]
print("Transferred, rejected invalid and stale changes, and restored both sites")
