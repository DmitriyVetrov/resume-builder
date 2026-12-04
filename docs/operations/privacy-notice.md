# Privacy notice — draft for the controller's review

Status: **draft** (P15, DD-P15-19). It describes what the system does as built and released. Before it is published (release checklist R-35), the controller fills in every `[CONTROLLER …]` field and has it reviewed; publishing it is a link from the sign-up page and the account page, or a page on the product's domain.

---

## Who is responsible

[CONTROLLER NAME], [CONTROLLER POSTAL ADDRESS], [CONTROLLER CONTACT E-MAIL] ("we") is the controller of the personal data processed by Resumiser.

## What we process and why

| Data | Why | Legal basis (GDPR Art. 6) |
|---|---|---|
| Your e-mail address and a hash of your password (never the password itself) | To give you an account and let you sign in | Contract (Art. 6(1)(b)) |
| Your resumes and their versions, and a photo if you add one | To store, edit and export the resumes you write | Contract |
| Technical logs: account ID, the action, time, request ID, IP address | To keep the service secure, to answer a disputed sign-in, password change, deletion or export, and to find faults. Logs never contain your resume content, e-mail address or password | Legitimate interest in security (Art. 6(1)(f)) |
| The text of a CV you choose to import | To turn it into a resume draft (see "CV import") | Contract, at your request |

We do not use your data for advertising, sell it, or profile you. The editor has no third-party trackers or analytics. Resumiser does not write your resume for you; it stores and lays out what you write.

## Where your data is

Your account, resumes and photos are stored in the European Union: Microsoft Azure in Germany (Germany West Central, with a copy in Germany North) and MongoDB Atlas on Azure in the same region. E-mail is sent through Azure Communication Services with data location Europe.

**CV import is the one exception.** When you import a CV, your browser extracts its text and sends that text to us; we send it to **Anthropic** (Claude), which processes it in the **United States** to produce a draft, and nothing else. The file itself and any photo never leave your browser. The import dialog tells you this before you start, and you can always create a resume without importing.

## Who processes data for us

| Sub-processor | What for | Where |
|---|---|---|
| Microsoft Azure | Hosting, storage, logs | Germany |
| Azure Communication Services | Sending account e-mails | Europe |
| MongoDB Atlas | Database and backups | Germany |
| Anthropic | CV import only | United States |

## How long we keep it

- **Your account and resumes:** until you delete them.
- **The trash:** a resume you delete stays in the trash for **30 days**, so you can restore it, and is then deleted permanently. You can delete it permanently at any time.
- **Account deletion:** when you delete your account, it is closed at once and all its data (account, resumes, versions, photos) is erased within **24 hours**.
- **Backups:** encrypted backups are kept for **30 days**. Data you deleted disappears from them when they expire; if a backup is ever restored, everything you had deleted is deleted again before the service goes back online.
- **Resume versions (snapshots):** 30 days.
- **Logs:** **30 days**.
- **Accounts whose e-mail address is not verified** are not deleted automatically, because you can already write resumes before verifying; delete the account yourself if you no longer want it.
- **Exports** (PDF, TXT and the data archive) are made in your browser and never stored by us.

## Your rights

You can, in the product:
- **see and download your data** (Account → Your data: one archive with your account details and every resume as JSON, PDF and TXT, with photos) — access and portability, Art. 15 and 20;
- **correct** anything you wrote, at any time — Art. 16;
- **delete** a resume or your whole account — Art. 17;
- **disconnect** an AI app you connected — withdrawal for that connection.

You can also object to processing based on our legitimate interest (Art. 21), ask us to restrict processing (Art. 18), or ask any question by writing to [CONTROLLER CONTACT E-MAIL]. You have the right to lodge a complaint with a supervisory authority, in particular in the EU member state where you live or work, or [CONTROLLER SUPERVISORY AUTHORITY].

## Security

Passwords are stored only as adaptive hashes; every resume, photo and export is available to its owner only; uploaded photos are re-encoded and stripped of metadata such as GPS location; all traffic is encrypted (HTTPS only). If a breach puts your data at risk, we tell you and, where the law requires it, the supervisory authority within 72 hours.

## Changes

We will tell you by e-mail before a change that affects how your data is used. Last updated: [CONTROLLER DATE OF PUBLICATION].
