"""Read-only, loopback-only server for the listening room."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import mimetypes
import os

root = Path(__file__).resolve().parents[1] / 'studio'
paths = ['index.html', 'bank.json', 'style.css', 'studio.js']
paths.extend('audio/' + f.name for f in (root/'audio').glob('*.wav'))
files = {'/'+name: ((root/name).read_bytes(), mimetypes.guess_type(name)[0]) for name in paths}
files['/'] = files['/index.html']


class Room(BaseHTTPRequestHandler):
    def do_GET(self, head=False):
        item = files.get(self.path.split('?')[0])
        if not item:
            self.send_error(404)
            return
        data, mime = item
        self.send_response(200)
        self.send_header('Content-Type', mime)
        self.send_header('Content-Length', str(len(data)))
        self.send_header('X-Content-Type-Options', 'nosniff')
        self.send_header('Content-Security-Policy', "default-src 'self'; object-src 'none'; frame-ancestors 'none'")
        self.send_header('X-Robots-Tag', 'noindex, nofollow')
        self.send_header('Cache-Control', 'no-cache')
        self.end_headers()
        if not head:
            self.wfile.write(data)

    def do_HEAD(self):
        self.do_GET(True)


if __name__ == '__main__':
    ThreadingHTTPServer(('127.0.0.1', int(os.environ.get('PORT', 18473))), Room).serve_forever()
