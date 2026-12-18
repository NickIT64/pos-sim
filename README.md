# POS-SIM

A homemade POS and payment terminal simulator. Built because I got curious what's actually happening inside the systems I support all day at work.

[![build](https://github.com/NickIT64/pos-sim/actions/workflows/build.yml/badge.svg)](https://github.com/NickIT64/pos-sim/actions/workflows/build.yml)

## Why I made this

I do L2 support for enterprise POS and payment systems. I spend all day looking at logs and tickets for systems I didn't build. So I figured, why not build one myself and see what breaks. Turns out a lot of things break. This is that project.

## What it does

You get three apps that talk to each other over TCP on your own PC:

- **POS-SIM** is the register. Cashier logs in with a PIN (default is `0000`), scans or taps items, presses TOTAL, then pays cash or card. Up to 4 lanes at once, each with its own terminal ID.
- **ZP200** is a fake payment host. It approves or declines card sales, catches duplicate sends and checks the batch totals at end of day.
- **POS.Management** is the back office. Edit the product catalog, change the host's approval rate live, reboot lanes, close batches.

Under the register sits **Omega**, the payment engine. It walks every sale through the steps a real terminal does: card checks, EMV tags, batch, host request, receipt. Everything it does goes into an NVP trace log, the same kind of log I read at work.

Sales, shifts, cashiers and business days get saved in a local SQLite database.

## How the pieces fit

```mermaid
flowchart LR
    subgraph Register PC
        UI[POS-SIM register<br/>WinForms] --> SM[Payment state machine]
        UI --> DB[(SQLite<br/>posdata.db)]
        UI --> OM[Omega engine]
        OM --> ST[(State file<br/>STAN, batch, SAF queue)]
        OM --> LOG[[Omega NVP log]]
        MG[POS.Management] -- "port 9001<br/>commands" --> UI
        MG --> DB
    end
    OM -- "port 9100<br/>0200 / 0220 / 0500" --> ZP[ZP200 host]
    MG -- "port 9101<br/>approval rate" --> ZP
```

| Project | What it is |
|---|---|
| `POS-SIM` | The register UI (WinForms, Windows only) |
| `Omega` | Payment engine. Card checks, batch, store-and-forward, host messages |
| `ZP200` | Host simulator (console app, runs anywhere) |
| `POS.Management` | Back office UI (WinForms, Windows only) |
| `POS.Shared` | Database, packets, money formatting, the payment state machine |
| `POS.Tests` | Unit and end-to-end tests |

## Running it

You need Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

Easiest way, from the repo folder in PowerShell:

```powershell
.\run-sim.ps1
```

That opens ZP200, the register and the Management Console in that order. If you'd rather start them by hand:

```powershell
dotnet run --project ZP200
dotnet run --project POS-SIM
dotnet run --project POS.Management
```

Start ZP200 first. If it's not running, card sales under $50 still go through offline and the rest decline with a 91. That's on purpose, see below.

ZP200 reads a few environment variables if you want to mess with it:

| Variable | Default | What it does |
|---|---|---|
| `ZP200_HOST` | `127.0.0.1` | IP to listen on. `localhost` and `any` work too |
| `ZP200_PORT` | `9100` | Port for sales |
| `ZP200_APPROVAL_RATE` | `50` | Percent of normal sales that get approved |
| `ZP200_DECLINE_ABOVE` | `5000` | Anything over this gets a 61 |

Data lives in `%AppData%\POS-SIM`: the database, the Omega logs and one small state file per lane.

Run the tests with `dotnet test`. They run on Linux and Mac too, only the two WinForms apps need Windows.

## A card sale, start to finish

Say you ring up a Snickers and a Cola and tap a card on lane 1.

1. TOTAL locks the basket at **$3.68**. If you edit the basket after this, the sale reopens and you have to press TOTAL again.
2. Omega gives it a TRS number and a STAN. Both are saved to disk, so a restart doesn't reuse them.
3. Card checks run locally: Luhn, BIN range (Visa or Mastercard only), expiry. A bad card stops here with a 14 or 54 and never reaches the host.
4. EMV tags get filled in and the sale is tagged with the open batch, say `B001`.
5. If there are offline sales waiting from earlier, they go to the host first.
6. Omega sends a 0200 to ZP200. Amounts always go over the wire as `3.68`, whatever language Windows is set to.
7. ZP200 answers with a 0210. `00` approved, `05` declined, `61` over the limit, `94` duplicate.
8. Approved sales go into the batch. Every sale, approved or declined, gets written to the database with the response code and auth code.

What goes over the wire looks like this (shortened, test card):

```
sg.MTI=0200|sg.TERMINALID=TERM-001|ng.STAN=000042|am.AMOUNT=3.68|sg.BATCHID=B001|sm.PAN=4111111111111111|...
sg.MTI=0210|ng.STAN=000042|cg.HOSTRESPCODE=00|sg.HOSTAUTHCODE=123456|bg.APPROVEDFLAG=true|...
```

The log file never has the full card number. It shows `411111******1111` and the track 2 data gets starred out.

### When the host is down

That's where store-and-forward (SAF) comes in. Real terminals do this too.

- Under the floor limit ($50 by default): the register approves it offline with response `Y3` and the receipt says APPROVED OFFLINE. The sale gets saved as a 0220 advice and sent to the host later. Track 2 is removed before it's stored.
- Over the floor limit: declined with `91`.
- If the request went out but no answer came back, it's declined. The host might have approved it, so approving offline could charge the customer twice. A real terminal would send a 0400 reversal here. That one's on the list.

The SAF queue is saved to disk, so closing the register doesn't lose those sales.

### End of day

MENU on the register, or CLOSE BATCH in Management. Omega sends any stored offline sales, then a 0500 with the card count and total. ZP200 compares that with what it approved. Match means `00` and the next batch opens. No match means `95` and the batch stays open so you can dig into it. Cash never goes to the host, it's just shown in the totals.

## What's simulated and what isn't

To be honest, this is a learning project, not something you'd plug into a real card reader.

| Real thing | In POS-SIM |
|---|---|
| ISO 8583 binary messages with bitmaps | Text NVP packets that use the same MTIs and response codes |
| Card reader and PIN pad | TAP and INSERT buttons with a test card |
| EMV chip cryptograms | Fixed sample tag values |
| Encrypted connection to the acquirer | Plain TCP on localhost |
| Reversals (0400) | Logged as needed, not sent yet |
| Real card data | Test numbers only, like `4111 1111 1111 1111`. Don't put real cards in here |

## What got fixed in this round

The first version was mostly written by AI and it showed. Things I found and fixed, roughly worst first:

- **Amounts broke on a PC with Bosnian regional settings.** Windows there writes 1.49 as `1,49`. The host read that as 149.00. Every amount on the wire and in the database now uses one fixed format, and money typed into the cash and price boxes accepts a dot or a comma.
- **Approved basket sales never got saved.** The database code threw every time because of how it read the new row ID inside a transaction.
- **You could void items after pressing TOTAL** and the card still got charged the old total.
- **Declined sales weren't recorded at all.**
- **Full track 2 data went into the log file.** Now masked, along with the PAN and expiry.
- **Every launch opened a new business day** and shifts never ended.
- **All lanes were TERM-001**, and cancelling the login on lane 2 closed every lane.
- **The database crashed if DB Browser for SQLite was open.** It now waits for the lock instead.
- **ZP200 crashed if you set the host to `localhost`** and never closed its connections.
- **Omega kept every transaction in memory forever.**
- **Management froze while waiting on the register** and could cut long replies in half.
- Removed `POS.Engine`. It was an echo server nothing used.

Added along the way: store-and-forward, batch close with reconciliation, duplicate detection on the host, STAN and TRS numbers that survive restarts, 69 tests, and a build on GitHub Actions.

## What's still coming

- [ ] 0400 reversals when the host goes quiet mid-sale
- [ ] Closing business days from Management
- [ ] Exporting transactions to CSV
- [ ] More than one cashier from the UI
- [ ] Refunds and voids
- [ ] Simulating the customer side too
- [ ] Some kind of visual for the packets flying around

## Full disclosure

I'm NOT a trained software engineer. I'm self-taught and coming at this from a support background. Most of the code here was written with AI. GPT did the first version, and this cleanup was done with Claude. I picked what to build, tested it and checked it against how the real systems behave at work. Figured it's better to just say that upfront.

---

Made by [Nikola Babic](https://linkedin.com/in/nikola-babic-it). Support engineer by day, messing around with making stuff by night.
