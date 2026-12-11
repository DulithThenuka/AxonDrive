# AxonDrive Web — Phase 01.4

React + TypeScript + Vite 8, Lucide icons, custom CSS tokens. The UI is a prototype with three fixed demo vehicles, a schematic SVG twin, sample diagnostic events, and a local in-memory fault simulator. No hardware, DB connection, auth, location tracking or remote commands are implemented. The health badge polls the existing API process-health endpoint through the Vite development proxy. A production deployment requires same-origin proxy routing for /health and /api.

From the repository root, in separate terminals:

```powershell
dotnet run --project backend/AxonDrive.API --no-launch-profile -- --urls http://127.0.0.1:5080
```

```powershell
cd apps/web
npm install
npm run build
npm run dev
```

Visit http://127.0.0.1:5173. Test each vehicle, component tab, search, navigation, notification toggle, lab injection and reset; stop and restart the API to test status. Do not use demo health scores as actual safety assessments.
