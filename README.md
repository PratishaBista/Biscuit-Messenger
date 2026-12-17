Here's mine and my friends' very own private chat app, which I've been wanting to make for AGES. And don't ask about the name. I was too lazy to brainstorm. I was too lazy to brainstorm. I happened to be munching on a biscuit apparently made from "kodo" and went with it (╥ ᴗ ╥). 

<p align="center">
  <img src="client/public/icons/icon-512.png" alt="Biscuit logo: a smiling pixel-art biscuit" width="160">
</p>

Biscuit is a private web messenger with real-time chat and peer-to-peer voice and video calls. It also shows what happens underneath: turn on "Stats for nerds" to see the route a call takes, how long each setup step took, and how the connection is doing.

## Features

- **Chat:** one-to-one messages, typing hints, unread counts, read receipts and online status. Messages written offline are sent after reconnecting.
- **Calls:** voice and video over WebRTC, with a TURN relay for when a direct connection isn't possible.
- **Stats for nerds:** candidate types, round-trip time, bitrate, codec, jitter, packet loss, encryption and a call setup timeline.
- **Privacy:** block people, hide your online status, turn off read receipts, or always relay calls so the other person doesn't see your IP address.
- **Accounts:** email confirmation, password reset, and logging out other devices.
- **Installable:** works as a PWA on phones and desktops.

| Home | Chat (Desktop) |
| :---: | :---: |
| <img src="vault/png/image.png" alt="Biscuit home page showing the main layout, conversation list, and online status indicators" width="420"> | <img src="vault/png/image-1.png" alt="Biscuit one-to-one chat interface displaying real-time messages, typing hints, and read receipts" width="420"> |

| Settings | Incoming call (mobile) |
| :---: | :---: |
| <img src="vault/png/image-2.png" alt="Biscuit settings page with privacy controls, call relay toggle, and Stats for nerds option" width="420"> | <img src="vault/png/image-3.png" alt="Incoming call notification on a phone running Biscuit as an installed web app" width="220"> |

| Part | Built with |
|---|---|
| API | ASP.NET Core 10 (minimal APIs), SignalR, EF Core, ASP.NET Core Identity |
| Client | React 19, TypeScript, Vite, Tailwind CSS 4 |
| Database | PostgreSQL 17 |
| Calls | WebRTC, coturn (STUN/TURN) |
| Email | MailKit, Mailpit in development |
| Tests | xUnit v3, Testcontainers |

## How it works

```mermaid
flowchart LR
    A[Browser A] <-->|"HTTPS + WebSocket"| S["API (REST + SignalR)"]
    B[Browser B] <-->|"HTTPS + WebSocket"| S
    S --> DB[(PostgreSQL)]
    A <-.->|"Audio and video, direct"| B
    A <-.->|"or relayed"| T["coturn (TURN)"]
    T <-.-> B
```

Messages go through the server. Call audio and video don't: the server only helps the two browsers find each other.

### Messages

1. The browser gives each message a unique ID and sends it over SignalR.
2. The API saves it, then sends it to every open tab of both people.
3. If the connection drops before the reply arrives, the browser sends it again with the same ID. A unique index stops it being saved twice.

Older messages load in pages with a cursor on `(CreatedDate, Id)`, so new messages don't shift the pages.

### Calls

```mermaid
sequenceDiagram
    participant A as Caller
    participant S as SignalR hub
    participant B as Callee
    A->>S: CallUser
    S->>B: IncomingCall
    B->>S: AcceptCall
    S->>A: CallAccepted
    A->>S: SendOffer (SDP)
    S->>B: ReceiveOffer
    B->>S: SendAnswer (SDP)
    S->>A: ReceiveAnswer
    A-->>B: ICE candidates, both ways through the hub
    A->>B: Encrypted audio and video (DTLS-SRTP)
```

- **Signaling** (SDP and ICE candidates) goes through the hub. Only the two tabs in the call can send it.
- **STUN** tells a browser its public address. **ICE** tests the possible paths and picks one that works.
- **TURN** relays the call when no direct path works, or when someone chose "Always relay". The API gives out short-lived TURN credentials, so the shared secret never reaches the browser. The relay can't read the media, because it's encrypted between the browsers.

### TCP and UDP

| Traffic | Runs over |
|---|---|
| REST requests | HTTPS over TCP |
| Messages and call signaling | WebSocket over TCP. SignalR falls back to Server-Sent Events or long polling if WebSockets are blocked |
| STUN | UDP |
| Call audio and video | SRTP over UDP |
| Browser to TURN relay | UDP, or TCP if UDP is blocked |

Messages use TCP because every one has to arrive, in order. Calls use UDP because late audio is useless: TCP would hold back new packets while it resends a lost one, and the call would stutter. With UDP, a lost packet is a brief glitch and the call carries on.

"Stats for nerds" shows which protocol a call is using, and Settings shows how the chat is connected.

### Login and security

- Logins are stored in the database, and the browser only gets an encrypted `HttpOnly` cookie. Logging out works immediately and closes open connections.
- Requests that change something, and WebSocket connections, are refused unless they come from the app's own origin.
- Login and the hub are rate limited. Five wrong passwords lock an account for 15 minutes.

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), [Node.js 22](https://nodejs.org) and [Docker](https://www.docker.com).

**1. Create your settings file**

```bash
cp .env.example .env
```

Open `.env` and choose a database password. It goes in two places: `POSTGRES_PASSWORD` and the connection string.

**2. Start the database and the local inbox**

```bash
docker compose up -d
```

**3. Create the tables and start the API**

```bash
dotnet tool restore
dotnet dev-certs https
cd API
dotnet ef database update
dotnet run --launch-profile https
```

**4. Start the client in a second terminal**

```bash
cd client
npm install
npm run dev
```

To try a call on one computer, log in with a second account in a private window.

### Use the call relay

Calls on the same network work without it. You need it for "Always relay" and for networks that block direct connections.

1. In `.env`, set `WebRtc__TurnUrls`, `WebRtc__TurnSecret` and `TURN_SECRET`. The two secrets must be the same. Use your computer's LAN or Tailscale IP, because `localhost` doesn't work here.
2. Run `docker compose --profile turn up -d` and restart the API.

### Use it on your phone

Browsers only allow the camera and microphone over HTTPS. [Tailscale](https://tailscale.com) gives your computer a private HTTPS address that only your own devices can open.

1. Install Tailscale on your computer and phone, and sign in to the same account.
2. Run `tailscale serve --bg --https=8443 http://localhost:5173`. It prints your address.
3. Put that address first in `Frontend__Origin` in `.env`, without a slash at the end, and restart the API. `.env.example` has an example.
4. Open the address on your phone. To install the app, choose **Add to Home screen** in the browser menu.

## Tests

```bash
dotnet test --project API.Tests
```

Docker must be running. The integration tests start their own PostgreSQL container and connect with real SignalR clients. To run only the unit tests, which don't need Docker, add `--filter-namespace API.Tests.Unit`.

## Limitations

- Messages are encrypted in transit but not end to end, so the server can read them. Call media is encrypted between the browsers.
- Incoming calls only ring while the app is open.
- A call ends if either side loses its connection to the server, for example when switching from Wi-Fi to mobile data.
- Who is online and who is in a call is kept in memory, so only one API instance can run at a time.
