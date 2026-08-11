# POS-SIM

A homemade POS / payment terminal simulator, built because I got curious what's actually happening inside the systems I support all day at work.

## Why I made this

I do L2 support for enterprise POS and payment systems. I spend all day looking at logs and tickets for systems I didn't build, so I figured - why not just build one myself and see what breaks? Turns out a lot of things break. This is that project.

## What it can do right now


- A terminal UI where a cashier can log in with a PIN and ring up a transaction - PS Pin is 0000
- A payment engine that walks a transaction through its whole life (loosely based on how real ISO 8583 flows work)
- The terminal and the engine actually talk to each other over TCP, like real POS hardware does
- Everything gets saved to a local SQLite database; cashiers, shifts, business days, transactions
- My own little logger, because reading logs is basically my day job so I wanted one here

## Recent updates

Register got a full overhaul:

- Bigger screen, styled to actually look like a real register, with a taskbar at the bottom
- Scan items by PLU or tap quick-item buttons - seeded with Snickers, Cola, Chips, and Water for now
- Real basket behavior: add, remove one, void an item, or clear the whole sale
- Ring up a total, then pay cash or card - cash opens a change calculator with bill presets so it actually feels like tendering a sale
- Full Management Console for the product catalog: add and edit items (PLU, name, price, department), toggle them active or inactive
- ZP200's approval/decline rate is now adjustable live from Management, default is 50%
- Management actually talks to the live running register over TCP now, not a fake connection
- Reboot a register in place, or run up to 4 at once to simulate multiple lanes

## The pieces

- POS-SIM - the terminal UI itself
- POS.Engine - the payment logic/state machine
- POS.Management - cashiers, shifts, business days
- POS.Shared - shared stuff everything else uses

## What's still coming

- [ ] Closing out shifts and business days properly
- [ ] Exporting transactions to CSV
- [ ] NVP logging
- [ ] Simulating the network just dying mid-transaction (very true to life)
- [ ] Support for more than one cashier
- [ ] Card flow simulation
- [ ] A host/auth engine (ISO 8583-ish)
- [ ] Simulating the customer side too
- [ ] Some kind of visual for the network packets flying around

## Full disclosure

I'm NOT a trained software engineer, I'm self-taught and coming at this from a support background. I've been using AI tools (Claude & CodeX mainly) as coding partners on this - bouncing ideas off it, getting unstuck, learning patterns I didn't know. The decisions are mine, but I'm not going to pretend I did it solo. Figured it's better to just say that upfront.

## One bug you should know about

If you have DB Browser for SQLite open while running this, it'll crash on startup because of a database lock. Close it first.

---

Made by [Nikola Babic](https://linkedin.com/in/nikola-babic-it) — support engineer by day, messing around with making stuff by night.
