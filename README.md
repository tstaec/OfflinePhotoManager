# Photo Manager

A Linux-compatible photo manager scaffold with an ASP.NET Core API and Angular frontend.

## Requirements

- .NET 10 SDK
- Node.js 24 and npm

## Run locally

Start the API:

```sh
dotnet run --project src/PhotoManager.Api --urls http://127.0.0.1:5000
```

In another terminal, install frontend dependencies and start Angular:

```sh
cd src/PhotoManager.Web
npm install
npm start
```

Open the local URL printed by Angular. The welcome page calls the API through the development proxy. The API endpoint can also be checked directly at `http://127.0.0.1:5000/api/hello`.

The workspace `TestData/` directory is local-only test input and is excluded from version control.
