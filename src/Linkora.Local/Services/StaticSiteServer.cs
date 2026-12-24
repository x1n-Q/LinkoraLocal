namespace Linkora.Local.Services;

internal static class StaticSiteServer
{
    // Python is already the selected static-site runtime. Supply a fixed handler rather
    // than exposing every file in the project (including .env and .git) with http.server.
    internal const string Python = """
import http.server, pathlib, socketserver, sys, urllib.parse
ROOT = pathlib.Path(sys.argv[1]).resolve()
PORT = int(sys.argv[2])
PUBLIC = {'.html','.htm','.css','.js','.mjs','.json','.map','.svg','.png','.jpg','.jpeg','.gif','.webp','.avif','.ico','.woff','.woff2','.ttf','.otf','.txt','.xml','.pdf','.webmanifest','.wasm','.mp4','.webm','.ogg','.mp3','.wav'}
class Handler(http.server.SimpleHTTPRequestHandler):
    def translate_path(self, path):
        raw = urllib.parse.unquote(urllib.parse.urlsplit(path).path)
        return str((ROOT / raw.lstrip('/')).resolve())
    def send_head(self):
        raw = urllib.parse.unquote(urllib.parse.urlsplit(self.path).path)
        path = pathlib.Path(self.translate_path(self.path))
        allowed = path.is_relative_to(ROOT) and not any(p.startswith('.') for p in pathlib.PurePosixPath(raw).parts if p not in ('/',''))
        if path.is_dir():
            allowed = allowed and ((path / 'index.html').is_file() or (path / 'index.htm').is_file())
        else:
            allowed = allowed and path.suffix.lower() in PUBLIC
        if not allowed:
            self.send_error(404)
            return None
        return super().send_head()
    def list_directory(self, path):
        self.send_error(404)
        return None
class Server(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True
with Server(('127.0.0.1', PORT), Handler) as server:
    print('Static website ready at http://127.0.0.1:' + str(PORT), flush=True)
    server.serve_forever()
""";
}
