const http = require('node:http');
const port = Number(process.env.PORT || 3000);
const host = '127.0.0.1';
http.createServer((request, response) => {
  response.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
  response.end(`<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Hello, Linkora Connect</title><style>body{margin:0;background:#f3f0e7;color:#282b26;font:17px system-ui;display:grid;min-height:100vh;place-items:center}main{padding:36px;max-width:580px}b{color:#813c42}h1{font-size:44px;letter-spacing:-1px}p{line-height:1.7;color:#6f725f}</style><main><b>LINKORA CONNECT</b><h1>Your project is running.</h1><p>You started this sample from a local folder. Connect your Linkora account to give it a public hostname.</p></main></html>`);
}).listen(port, host, () => console.log(`Hello Linkora is ready at http://${host}:${port}`));
