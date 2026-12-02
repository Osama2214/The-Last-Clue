"use strict";

function createGameConnection() {
    const connection = new signalR.HubConnectionBuilder()
        .withUrl("/hubs/game")
        .withAutomaticReconnect()
        .build();
    const subscriptions = new Map();

    async function subscribe(method, id) {
        await connection.invoke(method, id);
        subscriptions.set(method, id);
    }

    connection.onreconnected(async () => {
        try {
            for (const [method, id] of subscriptions) {
                await connection.invoke(method, id);
            }
        } catch {
            await connection.stop();
        }
    });

    // Exposed for the browser test harness only; the game script uses the returned API.
    if (typeof window !== "undefined") {
        window.__lastClueHub = connection;
    }

    return {
        start: () => connection.start(),
        stop: () => connection.stop(),
        on: (eventName, handler) => connection.on(eventName, handler),
        onReconnecting: handler => { connection.onreconnecting(handler); },
        onReconnected: handler => { connection.onreconnected(handler); },
        onClose: handler => { connection.onclose(handler); },
        joinRoom: id => subscribe("JoinRoom", id),
        joinGame: id => subscribe("JoinGame", id)
    };
}
