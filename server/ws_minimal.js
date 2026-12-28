'use strict';

const crypto = require('crypto');
const EventEmitter = require('events');

const WS_GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';
const MAX_FRAME_PAYLOAD = 2 * 1024 * 1024; // 2 MB safety cap

/**
 * Lightweight zero-dependency RFC 6455 WebSocket connection wrapper
 * tuned for low-latency real-time game servers (TCP_NODELAY + binary frames).
 */
class MinimalWebSocket extends EventEmitter {
  constructor(socket, req) {
    super();
    this.socket = socket;
    this.req = req;
    this.readyState = 1; // 1 = OPEN, 2 = CLOSING, 3 = CLOSED
    this.buffer = Buffer.alloc(0);
    this.fragmentOpcode = null;
    this.fragmentChunks = [];
    this.lastActivityMs = Date.now();

    try {
      socket.setNoDelay(true);
      socket.setKeepAlive(true, 15000);
    } catch (_) {}

    socket.on('data', (chunk) => this._onData(chunk));
    socket.on('error', (err) => {
      if (this.readyState !== 3) {
        this.emit('error', err);
      }
      this._markClosed(1006, err ? err.message : 'socket error');
    });
    socket.on('close', () => {
      this._markClosed(1006, 'closed');
    });
    socket.on('end', () => {
      this._markClosed(1000, 'end');
    });
  }

  get isOpen() {
    return this.readyState === 1 && this.socket && !this.socket.destroyed && this.socket.writable;
  }

  sendBinary(buf) {
    if (!this.isOpen) return false;
    const payload = Buffer.isBuffer(buf) ? buf : Buffer.from(buf);
    return this._writeFrame(0x2, payload);
  }

  sendText(str) {
    if (!this.isOpen) return false;
    const payload = Buffer.from(String(str), 'utf8');
    return this._writeFrame(0x1, payload);
  }

  ping(data) {
    if (!this.isOpen) return false;
    const payload = data ? (Buffer.isBuffer(data) ? data : Buffer.from(data)) : Buffer.alloc(0);
    return this._writeFrame(0x9, payload);
  }

  pong(data) {
    if (!this.isOpen) return false;
    const payload = data ? (Buffer.isBuffer(data) ? data : Buffer.from(data)) : Buffer.alloc(0);
    return this._writeFrame(0xA, payload);
  }

  close(code = 1000, reason = '') {
    if (this.readyState >= 2) return;
    this.readyState = 2;
    try {
      const reasonBuf = Buffer.from(reason || '', 'utf8');
      const body = Buffer.alloc(2 + reasonBuf.length);
      body.writeUInt16BE(code, 0);
      if (reasonBuf.length > 0) reasonBuf.copy(body, 2);
      this._writeFrame(0x8, body);
      this.socket.end();
    } catch (_) {
      try { this.socket.destroy(); } catch (__) {}
    }
    this._markClosed(code, reason);
  }

  terminate() {
    try { this.socket.destroy(); } catch (_) {}
    this._markClosed(1006, 'terminated');
  }

  _writeFrame(opcode, payload) {
    if (!this.socket || this.socket.destroyed || !this.socket.writable) return false;
    const len = payload.length;
    let header;
    if (len < 126) {
      header = Buffer.allocUnsafe(2);
      header[0] = 0x80 | (opcode & 0x0F);
      header[1] = len;
    } else if (len < 65536) {
      header = Buffer.allocUnsafe(4);
      header[0] = 0x80 | (opcode & 0x0F);
      header[1] = 126;
      header.writeUInt16BE(len, 2);
    } else {
      header = Buffer.allocUnsafe(10);
      header[0] = 0x80 | (opcode & 0x0F);
      header[1] = 127;
      header.writeBigUInt64BE(BigInt(len), 2);
    }

    try {
      this.socket.write(len > 0 ? Buffer.concat([header, payload]) : header);
      return true;
    } catch (_) {
      return false;
    }
  }

  _onData(chunk) {
    this.lastActivityMs = Date.now();
    this.buffer = this.buffer.length === 0 ? chunk : Buffer.concat([this.buffer, chunk]);

    while (this.buffer.length >= 2) {
      const first = this.buffer[0];
      const second = this.buffer[1];
      const fin = (first & 0x80) !== 0;
      const opcode = first & 0x0F;
      const masked = (second & 0x80) !== 0;
      let payloadLen = second & 0x7F;
      let offset = 2;

      if (payloadLen === 126) {
        if (this.buffer.length < 4) return;
        payloadLen = this.buffer.readUInt16BE(2);
        offset = 4;
      } else if (payloadLen === 127) {
        if (this.buffer.length < 10) return;
        const bigLen = this.buffer.readBigUInt64BE(2);
        if (bigLen > BigInt(MAX_FRAME_PAYLOAD)) {
          this.close(1009, 'Frame too large');
          return;
        }
        payloadLen = Number(bigLen);
        offset = 10;
      }

      if (payloadLen > MAX_FRAME_PAYLOAD) {
        this.close(1009, 'Frame too large');
        return;
      }

      const maskLen = masked ? 4 : 0;
      const totalFrameLen = offset + maskLen + payloadLen;
      if (this.buffer.length < totalFrameLen) return;

      let payload;
      if (masked) {
        const maskKey = this.buffer.subarray(offset, offset + 4);
        offset += 4;
        payload = Buffer.allocUnsafe(payloadLen);
        for (let i = 0; i < payloadLen; i++) {
          payload[i] = this.buffer[offset + i] ^ maskKey[i & 3];
        }
      } else {
        payload = Buffer.from(this.buffer.subarray(offset, offset + payloadLen));
      }

      this.buffer = this.buffer.subarray(totalFrameLen);
      this._handleFrame(fin, opcode, payload);
      if (this.readyState !== 1) return;
    }
  }

  _handleFrame(fin, opcode, payload) {
    // Control frames
    if (opcode === 0x8) {
      let code = 1000;
      let reason = '';
      if (payload.length >= 2) {
        code = payload.readUInt16BE(0);
        reason = payload.subarray(2).toString('utf8');
      }
      this.close(code, reason);
      return;
    }
    if (opcode === 0x9) {
      this.pong(payload);
      return;
    }
    if (opcode === 0xA) {
      this.emit('pong', payload);
      return;
    }

    // Data frames (support fragmentation)
    if (opcode === 0x1 || opcode === 0x2) {
      if (fin) {
        this.emit('message', payload, opcode === 0x2);
      } else {
        this.fragmentOpcode = opcode;
        this.fragmentChunks = [payload];
      }
    } else if (opcode === 0x0 && this.fragmentOpcode !== null) {
      this.fragmentChunks.push(payload);
      if (fin) {
        const combined = Buffer.concat(this.fragmentChunks);
        const isBinary = this.fragmentOpcode === 0x2;
        this.fragmentOpcode = null;
        this.fragmentChunks = [];
        this.emit('message', combined, isBinary);
      }
    }
  }

  _markClosed(code, reason) {
    if (this.readyState === 3) return;
    this.readyState = 3;
    this.emit('close', code, reason);
  }
}

function attachWebSocketUpgrade(httpServer, pathPrefix, onConnection) {
  httpServer.on('upgrade', (req, socket, head) => {
    try {
      const urlObj = new URL(req.url || '/', 'http://localhost');
      if (pathPrefix && urlObj.pathname !== pathPrefix) {
        socket.write('HTTP/1.1 404 Not Found\r\nConnection: close\r\n\r\n');
        socket.destroy();
        return;
      }

      const key = req.headers['sec-websocket-key'];
      if (!key) {
        socket.write('HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n');
        socket.destroy();
        return;
      }

      const accept = crypto
        .createHash('sha1')
        .update(key.trim() + WS_GUID)
        .digest('base64');

      const headers = [
        'HTTP/1.1 101 Switching Protocols',
        'Upgrade: websocket',
        'Connection: Upgrade',
        `Sec-WebSocket-Accept: ${accept}`,
        '\r\n'
      ].join('\r\n');

      socket.write(headers);
      const ws = new MinimalWebSocket(socket, req);
      onConnection(ws, req, urlObj);
      if (head && head.length > 0) {
        ws._onData(head);
      }
    } catch (err) {
      try { socket.destroy(); } catch (_) {}
    }
  });
}

module.exports = {
  MinimalWebSocket,
  attachWebSocketUpgrade
};
