// 연습 페이지를 http://localhost:8765/ 로 띄우는 작은 서버 (node serve.js)
const http = require('http'), fs = require('fs'), path = require('path');
http.createServer((req, res) => {
  fs.readFile(path.join(__dirname, 'seat-test.html'), (err, data) => {
    if (err) { res.writeHead(500); res.end(String(err)); return; }
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
    res.end(data);
  });
}).listen(8765, '127.0.0.1', () => console.log('http://localhost:8765/'));
