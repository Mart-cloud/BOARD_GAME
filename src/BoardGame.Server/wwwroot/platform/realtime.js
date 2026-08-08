'use strict';

(() => {
  class ServerClock {
    constructor() {
      this.serverEpochAtSync = Number.NaN;
      this.monotonicTimeAtSync = Number.NaN;
    }

    synchronize(serverTimeUtc) {
      const serverTime = typeof serverTimeUtc === 'number'
        ? serverTimeUtc
        : new Date(serverTimeUtc).getTime();
      if (!Number.isFinite(serverTime)) return false;
      this.serverEpochAtSync = serverTime;
      this.monotonicTimeAtSync = performance.now();
      return true;
    }

    now() {
      if (!Number.isFinite(this.serverEpochAtSync) || !Number.isFinite(this.monotonicTimeAtSync)) {
        return Date.now();
      }
      return this.serverEpochAtSync + (performance.now() - this.monotonicTimeAtSync);
    }
  }

  class ReconnectBackoff {
    constructor(maximumDelayMilliseconds = 10000) {
      this.maximumDelayMilliseconds = maximumDelayMilliseconds;
      this.attempt = 0;
    }

    reset() {
      this.attempt = 0;
    }

    nextDelay() {
      const delay = Math.min(1000 * (2 ** this.attempt), this.maximumDelayMilliseconds);
      this.attempt += 1;
      return delay;
    }
  }

  function installConnectionRecovery({ isConnected, connect, synchronize, heartbeat, heartbeatMilliseconds = 15000 }) {
    const recover = () => {
      if (isConnected()) synchronize?.();
      else connect();
    };
    const onVisible = () => {
      if (document.visibilityState === 'visible') recover();
    };
    window.addEventListener('online', recover);
    document.addEventListener('visibilitychange', onVisible);
    const heartbeatTimer = window.setInterval(() => {
      if (isConnected()) heartbeat?.();
    }, heartbeatMilliseconds);
    return () => {
      window.removeEventListener('online', recover);
      document.removeEventListener('visibilitychange', onVisible);
      window.clearInterval(heartbeatTimer);
    };
  }

  globalThis.BoardGameRealtime = Object.freeze({
    createServerClock: () => new ServerClock(),
    createReconnectBackoff: maximumDelayMilliseconds => new ReconnectBackoff(maximumDelayMilliseconds),
    installConnectionRecovery,
    isConnectionStale: (lastMessageAt, staleMilliseconds = 45000) =>
      Number.isFinite(lastMessageAt) && performance.now() - lastMessageAt >= staleMilliseconds
  });
})();
