# Stock Scanner

Rule 1: today's open >= 2% above yesterday's close -> `IsSelected = true`.

## Run

Backend (needs .NET 10 SDK; targets net10.0; for an older SDK change the TargetFramework and EF package version in the .csproj):

    cd backend
    dotnet run

Runs on http://localhost:5080. Set the password in `backend/appsettings.json` (ConnectionStrings:Default). Tables are created automatically in database `stockscanner` (shows up in pgAdmin).

Frontend (Node 20+):

    cd frontend
    npm install
    npm start

Open http://localhost:4200 and click **Get All Stocks** in the navbar.

## How it works

- Market data: Yahoo Finance public chart endpoint (free, no API key, unofficial, delayed ~15 min).
- `POST /api/stocks/fetch`  -> calls the API, applies the rule, saves to DB (the navbar button).
- `GET  /api/stocks`        -> reads saved data from DB.
- `DailyScanWorker` runs the same scan once a day at 09:15 IST, Mon-Fri (`Scanner:ScanTimeIst`).
- Universe: all NSE EQ-series stocks, loaded from NSE's official EQUITY_L.csv (cached as nse_symbols.csv). Threshold, parallelism and series live in `backend/appsettings.json`.

## OHLC timing

The latest candle is always the most recent trading day.
- Market open (9:15-3:30 IST): today's running OHLC. Open is fixed, High/Low/Close keep changing.
- Before open, weekends, holidays: last trading day's OHLC.
- Gap % compares that day's open with the previous day's close.

## 6 MR (6-month record)

Shown under the **6 MR** option in the navbar.
- x = highest High of the previous ~6 months (today's candle excluded)
- y = today's close (live price while the market is open)
- A stock is shown only if y > x. Stocks with fewer than ~100 trading days of history are skipped.
- Existing databases get the two new columns (`SixMonthHigh`, `IsSixMonthRecord`) added automatically at startup.
