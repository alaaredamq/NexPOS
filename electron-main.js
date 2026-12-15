const { app, BrowserWindow, Menu, Tray, nativeImage, shell, dialog, ipcMain, screen } = require('electron');
const { spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const crypto = require('crypto');

// The product was renamed NexPos -> Coduo POS, which would move Electron's default data folder (%AppData%\<productName>).
// That folder holds the login key (jwt.key), the logs and the window's saved preferences, so keep using the old one:
// an update then does not log everyone out or lose their settings. Must run before the single-instance lock below.
app.setPath('userData', path.join(app.getPath('appData'), 'NexPos'));

// Only one Coduo POS may run: Web.exe binds a fixed port and owns the database. A second launch (shortcut, taskbar,
// double-clicking twice while the first is still starting) hands over to the running copy and exits at once, before
// it starts a server or opens a window. app.quit() alone is asynchronous, so whenReady below also checks this flag.
const isPrimaryInstance = app.requestSingleInstanceLock();
if (!isPrimaryInstance) {
  app.quit();
}
// Set once the server is up and the window exists. A second launch before that has nothing to show yet; the first
// copy opens its window as soon as it is ready anyway.
let startupDone = false;
// Starting Coduo POS again brings the window back, also when it is hidden in the tray.
app.on('second-instance', () => {
  if (startupDone) showMainWindow();
});

// The web app refuses to start without Jwt:SecretKey. An installed copy has no user-secrets,
// so generate a random per-machine key on first launch and keep it in the user's app-data folder.
function getJwtSecretKey() {
  if (process.env.Jwt__SecretKey) return process.env.Jwt__SecretKey;
  const keyFile = path.join(app.getPath('userData'), 'jwt.key');
  try {
    const existing = fs.readFileSync(keyFile, 'utf8').trim();
    if (existing.length >= 32) return existing;
  } catch (_) { /* first launch */ }
  const key = crypto.randomBytes(48).toString('base64');
  fs.mkdirSync(path.dirname(keyFile), { recursive: true });
  fs.writeFileSync(keyFile, key, { encoding: 'utf8', mode: 0o600 });
  return key;
}

let mainWindow = null;
let dotnetProcess = null;
// Web.exe ends with this code when this PC was switched to another role (main PC / extra PC): it must start again, in that role.
const ROLE_CHANGED_EXIT_CODE = 75;
let tray = null;
// True once the app is really shutting down (tray "Quit", Windows sign-out, app.quit()): only then may the window close.
let quitting = false;
let trayHintShown = false;
// Closing the window hides it to the tray and keeps the app (and its server) running, so it is visible and controllable
// from the notification area. NEXPOS_QUIT_ON_CLOSE=1 brings back "closing the window quits".
const QUIT_ON_CLOSE = process.env.NEXPOS_QUIT_ON_CLOSE === '1';
// NEXPOS_APP_URL lets a test run point the shell at a server on another port (e.g. an isolated demo DB).
const APP_URL = process.env.NEXPOS_APP_URL || 'http://localhost:5000';
// Page the main window opens. '/' is the Razor app; NEXPOS_START_PATH=/app opens the React client while it is
// being migrated (at Cutover the server's home redirect points to /app and this stays '/').
const START_PATH = process.env.NEXPOS_START_PATH || '/';
// Set by the Visual Studio "Electron" profile: the web app is already running under the debugger
// (the value is its process id), so connect to it instead of starting Web.exe.
const EXTERNAL_SERVER_PID = Number(process.env.NEXPOS_EXTERNAL_SERVER) || 0;
const MAX_RETRIES = 30;
const RETRY_DELAY = 1000; // 1 second

// Function to check if the server is ready
function checkServerReady(retries = 0) {
  return new Promise((resolve, reject) => {
    if (retries >= MAX_RETRIES) {
      reject(new Error('Server failed to start within timeout period'));
      return;
    }

    const http = require('http');
    const again = () => setTimeout(() => checkServerReady(retries + 1).then(resolve).catch(reject), RETRY_DELAY);
    const req = http.get(APP_URL, (res) => {
      res.resume();
      if (res.statusCode === 200 || res.statusCode === 302) {
        console.log('Server is ready!');
        resolve(true);
      } else {
        again();
      }
    });

    // A timeout destroys the request with an error, so both end here: one next try, not two.
    req.on('error', again);
    req.setTimeout(500, () => req.destroy(new Error('timeout')));
  });
}

// True when something already answers on APP_URL. Fails fast (connection refused) in the normal case.
function serverAnswers() {
  return new Promise((resolve) => {
    const req = require('http').get(APP_URL, (res) => { res.resume(); resolve(true); });
    req.on('error', () => resolve(false));
    req.setTimeout(1500, () => { req.destroy(); resolve(false); });
  });
}

// We hold the single-instance lock, so a Web.exe from our own folder that is still running was left behind by a copy
// that crashed or was ended in Task Manager. It still holds the port and the database (and after an update it is the
// previous version), so end it before starting ours. Only that exact file is ended, never another program's Web.exe.
async function endLeftoverServer(exePath) {
  if (process.platform !== 'win32' || !(await serverAnswers())) return;
  const { execFile } = require('child_process');
  const script =
    "Get-CimInstance Win32_Process -Filter \"Name='Web.exe'\" | " +
    'Where-Object { $_.ExecutablePath -eq $env:NEXPOS_WEB_EXE } | ' +
    'ForEach-Object { Stop-Process -Id $_.ProcessId -Force; $_.ProcessId }';
  await new Promise((resolve) => {
    execFile('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', script], {
      windowsHide: true,
      timeout: 10000,
      env: Object.assign({}, process.env, { NEXPOS_WEB_EXE: exePath }),
    }, (error, stdout) => {
      if (error) console.error('Could not check for a leftover server:', error.message);
      else if (stdout.trim()) console.log(`Ended leftover server process(es): ${stdout.trim()}`);
      resolve();
    });
  });
  // Give Windows a moment to release the port.
  for (let i = 0; i < 10 && (await serverAnswers()); i++) await new Promise((r) => setTimeout(r, 300));
}

// Function to start the .NET application
async function startDotNetApp() {
  const exePath = findServerExe();
  if (exePath) await endLeftoverServer(exePath);
  return spawnDotNetApp();
}

// The Web.exe startDotNetApp will run, or null when it falls back to "dotnet run" / reports it missing.
function findServerExe() {
  const isDev = process.env.NODE_ENV === 'development' || !app.isPackaged;
  const candidates = isDev
    ? [
        path.join(__dirname, 'publish', 'app', 'Web.exe'),
        path.join(__dirname, 'Web', 'bin', 'Release', 'net9.0', 'win-x64', 'Web.exe'),
        path.join(__dirname, 'Web', 'bin', 'Release', 'net9.0', 'Web.exe'),
        path.join(__dirname, 'Web', 'bin', 'Debug', 'net9.0', 'Web.exe')
      ]
    : [
        path.join(path.dirname(process.execPath), 'app', 'Web.exe'),
        path.join(process.resourcesPath, 'app', 'Web.exe'),
        path.join(__dirname, 'app', 'Web.exe'),
        path.join(__dirname, 'Web.exe')
      ];
  return candidates.find((p) => fs.existsSync(p)) || null;
}

function spawnDotNetApp() {
  return new Promise((resolve, reject) => {
    // Determine the path to the .NET executable
    const isDev = process.env.NODE_ENV === 'development' || !app.isPackaged;
    
    let dotnetExePath;
    let workingDir;
    
    if (isDev) {
      // Development: prefer an optimised published build, then Release, then Debug.
      const devPaths = [
        path.join(__dirname, 'publish', 'app', 'Web.exe'),
        path.join(__dirname, 'Web', 'bin', 'Release', 'net9.0', 'win-x64', 'Web.exe'),
        path.join(__dirname, 'Web', 'bin', 'Release', 'net9.0', 'Web.exe'),
        path.join(__dirname, 'Web', 'bin', 'Debug', 'net9.0', 'Web.exe')
      ];
      
      for (const devPath of devPaths) {
        if (fs.existsSync(devPath)) {
          dotnetExePath = devPath;
          workingDir = path.dirname(devPath);
          break;
        }
      }
      
      // If no exe found, try using dotnet CLI
      if (!dotnetExePath) {
        const projectPath = path.join(__dirname, 'Web', 'Web.csproj');
        if (fs.existsSync(projectPath)) {
          console.log('Using dotnet CLI to run the project...');
          dotnetProcess = spawn('dotnet', ['run', '--project', projectPath], {
            cwd: __dirname,
            shell: true,
            stdio: 'pipe'
          });
          setTimeout(() => {
            checkServerReady()
              .then(() => resolve())
              .catch((error) => {
                console.error('Server check failed:', error);
                reject(error);
              });
          }, 2000);
          return;
        } else {
          reject(new Error(`Could not find Web.exe or Web.csproj. Checked paths: ${devPaths.join(', ')}`));
          return;
        }
      }
    } else {
      // Production: extraFiles copies publish/app to <install dir>/app, next to Coduo POS.exe.
      const prodPaths = [
        path.join(path.dirname(process.execPath), 'app', 'Web.exe'),
        path.join(process.resourcesPath, 'app', 'Web.exe'),
        path.join(__dirname, 'app', 'Web.exe'),
        path.join(__dirname, 'Web.exe')
      ];
      
      for (const prodPath of prodPaths) {
        if (fs.existsSync(prodPath)) {
          dotnetExePath = prodPath;
          workingDir = path.dirname(prodPath);
          break;
        }
      }
      
      if (!dotnetExePath) {
        reject(new Error(`Could not find Web.exe in production. Checked: ${prodPaths.join(', ')}`));
        return;
      }
    }

    console.log(`Starting .NET app from: ${dotnetExePath}`);
    // No shell: a cmd.exe wrapper breaks on install paths with spaces ("Program Files") and
    // kill() would only end cmd.exe, leaving Web.exe holding the port and the database.
    dotnetProcess = spawn(dotnetExePath, [], {
      cwd: workingDir || path.dirname(dotnetExePath),
      shell: false,
      windowsHide: true,
      stdio: 'pipe',
      env: Object.assign({}, process.env, {
        Jwt__SecretKey: getJwtSecretKey(),
        // The install dir may not be writable, so keep logs in the user's app-data folder.
        NEXPOS_LOG_DIR: process.env.NEXPOS_LOG_DIR || path.join(app.getPath('userData'), 'logs'),
        // Packaged / published runs use the Production pipeline (no DeveloperExceptionPage,
        // Serilog at Warning). Debug dev runs keep whatever the profile sets.
        ASPNETCORE_ENVIRONMENT: dotnetExePath.includes(`${path.sep}Debug${path.sep}`) ? (process.env.ASPNETCORE_ENVIRONMENT || 'Development') : 'Production',
        // Lets a new PC be asked whether it is the shop's main PC or an extra one: only this window can show the question.
        NEXPOS_DESKTOP: '1',
        DOTNET_TieredPGO: '1',
        DOTNET_TieredCompilation: '1'
      })
    });

    // Log output for debugging
    if (dotnetProcess.stdout) {
      dotnetProcess.stdout.on('data', (data) => {
        console.log(`[.NET] ${data.toString()}`);
      });
    }

    if (dotnetProcess.stderr) {
      dotnetProcess.stderr.on('data', (data) => {
        console.error(`[.NET Error] ${data.toString()}`);
      });
    }

    dotnetProcess.on('error', (error) => {
      console.error('Failed to start .NET process:', error);
      reject(error);
    });

    dotnetProcess.on('exit', (code) => {
      console.log(`.NET process exited with code ${code}`);
      if (code === ROLE_CHANGED_EXIT_CODE && !quitting) {
        spawnDotNetApp()
          .then(() => { if (mainWindow) mainWindow.loadURL(APP_URL + START_PATH); })
          .catch((error) => dialog.showErrorBox('Coduo POS', `Coduo POS could not start again. Please close it and open it again.\n\n${error.message}`));
        return;
      }
      if (code !== 0 && code !== null) {
        console.error('Application exited unexpectedly');
      }
    });

    // Start polling immediately — checkServerReady already retries every second.
    checkServerReady()
      .then(() => resolve())
      .catch((error) => {
        console.error('Server check failed:', error);
        reject(error);
      });
  });
}

// Create the main window
function createWindow() {
  // Size the window to the usable screen area (minus taskbar). A fixed 1400x900 with a
  // 1024x768 minimum doesn't fit a 1366x768 display, or a larger one with Windows scaling
  // (125% leaves ~1093x614 DIPs), so the bottom/right of the app ended up off-screen.
  const { width: workW, height: workH } = screen.getPrimaryDisplay().workAreaSize;
  const fitsPreferred = workW >= 1400 && workH >= 900;

  mainWindow = new BrowserWindow({
    width: Math.min(1400, workW),
    height: Math.min(900, workH),
    minWidth: Math.min(900, workW),
    minHeight: Math.min(560, workH),
    webPreferences: {
      nodeIntegration: false,
      contextIsolation: true,
      webSecurity: true,
      preload: path.join(__dirname, 'electron-preload.js')
    },
    icon: path.join(__dirname, 'assets', 'icon.png'), // Optional: add an icon
    show: false // Don't show until ready
  });

  // No File/Edit/View menu bar - it's a kiosk-style POS, not a document app.
  Menu.setApplicationMenu(null);

  setupWebContents(mainWindow.webContents);

  // Load the application
  mainWindow.loadURL(APP_URL + START_PATH);

  // Show window when ready
  mainWindow.once('ready-to-show', () => {
    // On small screens the preferred size doesn't fit, so use all the room there is.
    if (!fitsPreferred) mainWindow.maximize();
    mainWindow.show();
    mainWindow.focus();
  });

  // The X button hides the window instead of ending the app; the tray icon says it is still running.
  mainWindow.on('close', (event) => {
    if (quitting || QUIT_ON_CLOSE || !tray) return;
    event.preventDefault();
    mainWindow.hide();
    if (!trayHintShown) {
      trayHintShown = true;
      showTrayHint();
    }
  });

  // Windows sign-out / shutdown must not be blocked by the hide-on-close above.
  mainWindow.on('session-end', () => {
    quitting = true;
  });

  // Handle window closed
  mainWindow.on('closed', () => {
    mainWindow = null;
  });
}

// Brings the main window back (creating it if it was destroyed), from the tray, a second launch or a tray click.
function showMainWindow() {
  if (!mainWindow) {
    createWindow();
    return;
  }
  if (mainWindow.isMinimized()) mainWindow.restore();
  if (!mainWindow.isVisible()) mainWindow.show();
  mainWindow.focus();
}

function showTrayHint() {
  if (!tray || process.platform !== 'win32') return;
  tray.displayBalloon({
    iconType: 'info',
    title: 'Coduo POS is still running',
    content: 'It keeps running in the tray. Right-click the icon to open it or quit.\nالنظام ما زال يعمل. انقر بزر الماوس الأيمن على الأيقونة.',
  });
}

// "Quit" is the one way to stop the app (and the server it started), so ask first: nothing can be sold or backed up afterwards.
async function confirmQuit() {
  const external = EXTERNAL_SERVER_PID > 0;
  const { response } = await dialog.showMessageBox({
    type: 'question',
    buttons: ['Quit', 'Cancel'],
    defaultId: 1,
    cancelId: 1,
    title: 'Coduo POS',
    message: 'Quit Coduo POS?',
    detail: external
      ? 'The server was started by Visual Studio and keeps running until you stop debugging there.'
      : 'Nothing can be sold, printed or backed up until Coduo POS is opened again.',
  });
  if (response === 0) app.quit();
}

function createTray() {
  const iconFile = path.join(__dirname, 'assets', process.platform === 'win32' ? 'icon.ico' : 'icon.png');
  let image = nativeImage.createFromPath(iconFile);
  if (image.isEmpty()) image = nativeImage.createFromPath(path.join(__dirname, 'assets', 'icon.png'));
  if (process.platform !== 'win32') image = image.resize({ width: 16, height: 16 });

  tray = new Tray(image);
  tray.setToolTip('Coduo POS - running');

  tray.setContextMenu(
    Menu.buildFromTemplate([
      { label: 'Coduo POS is running  |  النظام يعمل', enabled: false },
      { type: 'separator' },
      { label: 'Open Coduo POS  |  فتح', click: () => showMainWindow() },
      { type: 'separator' },
      { label: 'Quit Coduo POS  |  إغلاق', click: () => void confirmQuit() },
    ]),
  );
  tray.on('click', () => showMainWindow());
}

const isAppUrl = (url) => {
  try {
    return new URL(url).origin === APP_URL;
  } catch {
    return false;
  }
};

// UI zoom shared by every app window; chosen from the screen size on first use.
let uiZoom = null;

// The page is laid out for roughly this many CSS px of width: a smaller screen gets zoomed out toward it
// so more fits, but never below MIN_ZOOM (below that the text stops being readable at arm's length).
// It was 1800 / 0.65, which put a 1366x768 laptop at 76% - 11px body text and 9px captions. At 1500 / 0.8 the
// same laptop runs at 91%, text is ~20% larger, and the till and tables still fit (see css/pages/pos.css
// and css/site.css, which adapt to widths down to ~900 CSS px). Raise TARGET_CSS_WIDTH for denser, smaller UI.
const TARGET_CSS_WIDTH = 1500;
const MIN_ZOOM = 0.8;

// Shared setup for the main window and any popup windows the app opens (e.g. Add Product).
function setupWebContents(contents) {
  // Scale the UI down on smaller screens so more fits (cart rows, product tiles, table columns).
  // Re-applied after every load because navigation can reset it.
  if (uiZoom === null) {
    // workAreaSize is in DIPs, so Windows display scaling is already accounted for.
    // Aim for TARGET_CSS_WIDTH of width; never enlarge, never go below MIN_ZOOM.
    const { width } = screen.getPrimaryDisplay().workAreaSize;
    uiZoom = Math.min(1, Math.max(MIN_ZOOM, Math.round((width / TARGET_CSS_WIDTH) * 100) / 100));
  }
  contents.on('did-finish-load', () => contents.setZoomFactor(uiZoom));

  // Ctrl + / Ctrl - / Ctrl 0 to adjust the size (the removed menu carried these too).
  contents.on('before-input-event', (event, input) => {
    if (input.type !== 'keyDown' || !input.control) return;
    const key = input.key;
    if (key === '=' || key === '+') uiZoom = Math.min(1.5, uiZoom + 0.05);
    else if (key === '-') uiZoom = Math.max(0.5, uiZoom - 0.05);
    else if (key === '0') uiZoom = 1;
    else return;
    uiZoom = Math.round(uiZoom * 100) / 100;
    contents.setZoomFactor(uiZoom);
    event.preventDefault();
  });

  // The removed menu also carried the reload/DevTools shortcuts; keep those for development only.
  if (!app.isPackaged) {
    contents.on('before-input-event', (event, input) => {
      if (input.type !== 'keyDown') return;
      if (input.key === 'F12') {
        contents.toggleDevTools();
        event.preventDefault();
      } else if (input.control && input.key.toLowerCase() === 'r') {
        contents.reload();
        event.preventDefault();
      }
    });
  }

  // App pages opened with window.open get their own app window; external links go to the default browser.
  contents.setWindowOpenHandler(({ url }) => {
    if (isAppUrl(url)) {
      return {
        action: 'allow',
        overrideBrowserWindowOptions: {
          minWidth: 400,
          minHeight: 400,
          icon: path.join(__dirname, 'assets', 'icon.png'),
          webPreferences: {
            nodeIntegration: false,
            contextIsolation: true,
            webSecurity: true,
            preload: path.join(__dirname, 'electron-preload.js')
          }
        }
      };
    }
    shell.openExternal(url);
    return { action: 'deny' };
  });

  contents.on('did-create-window', (childWindow) => {
    setupWebContents(childWindow.webContents);
  });

  // Prevent navigation to external URLs
  contents.on('will-navigate', (event, navigationUrl) => {
    if (!isAppUrl(navigationUrl)) {
      event.preventDefault();
      shell.openExternal(navigationUrl);
    }
  });
}

// Barcode sticker printing: silent (no OS/Electron dialog), sent straight to the sticker
// printer chosen on this machine (or the system default if none is chosen) via a hidden
// BrowserWindow that loads the label HTML built by the web app. The web app remembers the
// chosen printer per machine in localStorage, so each till can use its own label printer.
const isAppPage = (event) => new URL(event.senderFrame.url).origin === APP_URL;

ipcMain.handle('sticker:printers', async (event) => {
  if (!isAppPage(event)) return [];
  const printers = await event.sender.getPrintersAsync();
  return printers.map((p) => ({ name: p.name, displayName: p.displayName, isDefault: p.isDefault }));
});

ipcMain.handle('sticker:print', async (event, { html, printerName, copies, widthMm, heightMm }) => {
  // Only the app's own pages may print.
  if (!isAppPage(event)) {
    return { success: false, failureReason: 'forbidden' };
  }
  // The renderer clamps these too; clamp again so a bad value can't hand the printer a huge
  // (or zero/negative) job or a nonsense page size.
  const copyCount = Math.min(100, Math.max(1, Math.floor(Number(copies) || 1)));
  const width = Math.min(150, Math.max(15, Number(widthMm) || 40));
  const height = Math.min(150, Math.max(10, Number(heightMm) || 25));
  const printWin = new BrowserWindow({ show: false, webPreferences: { javascript: false } });
  try {
    await printWin.loadURL('data:text/html;charset=UTF-8,' + encodeURIComponent(String(html)));
    // Race against a timeout so a stuck print job (e.g. a printer that's off/offline)
    // can't leave this hidden window - or the renderer's awaited IPC call - hanging forever.
    const result = await Promise.race([
      new Promise((resolve) => {
        printWin.webContents.print(
          {
            silent: true,
            printBackground: true,
            deviceName: printerName || undefined,
            copies: copyCount,
            margins: { marginType: 'none' },
            pageSize: { width: Math.round(width * 1000), height: Math.round(height * 1000) }, // microns
          },
          (success, failureReason) => resolve({ success, failureReason }),
        );
      }),
      // Bigger jobs take longer to hand off, so grow the ceiling with the copy count.
      new Promise((resolve) =>
        setTimeout(() => resolve({ success: false, failureReason: 'timeout' }), 15000 + copyCount * 500),
      ),
    ]);
    if (!result.success) console.error('Sticker print failed:', result.failureReason || '(no reason given)');
    return result;
  } finally {
    printWin.close();
  }
});

// Fire a cheap request so EF builds its model and warms the connection pool before the
// first real page is requested. Non-fatal.
function warmUp() {
  return new Promise((resolve) => {
    const http = require('http');
    let pending = 2;
    const done = () => { if (--pending <= 0) resolve(); };
    // Health endpoint warms the pipeline; the login page warms Razor view compilation.
    ['/api/Health', '/en/Account/Login'].forEach((p) => {
      const req = http.get(`${APP_URL}${p}`, (res) => { res.resume(); res.on('end', done); });
      req.on('error', done);
      req.setTimeout(4000, () => { req.destroy(); done(); });
    });
  });
}

// App event handlers
app.whenReady().then(async () => {
  if (!isPrimaryInstance) return;
  try {
    if (EXTERNAL_SERVER_PID) {
      console.log('Using the web app started by Visual Studio...');
      await checkServerReady();
      // Quit when the debug session stops, rather than leaving a window on a dead server.
      setInterval(() => {
        try {
          process.kill(EXTERNAL_SERVER_PID, 0);
        } catch {
          app.quit();
        }
      }, 2000);
    } else {
      console.log('Starting .NET application...');
      await startDotNetApp();
    }
    await warmUp();
    console.log('Creating Electron window...');
    createTray();
    createWindow();
    startupDone = true;
  } catch (error) {
    console.error('Failed to start application:', error);
    dialog.showErrorBox('Coduo POS failed to start',
      `${error.message}\n\nLogs: ${path.join(app.getPath('userData'), 'logs')}`);
    app.quit();
  }
});

app.on('window-all-closed', () => {
  // On Windows and Linux, quit when all windows are closed
  // On macOS, keep the app running even when all windows are closed
  if (process.platform !== 'darwin') {
    // Kill the .NET process
    if (dotnetProcess) {
      console.log('Terminating .NET process...');
      dotnetProcess.kill();
      dotnetProcess = null;
    }
    app.quit();
  }
});

app.on('activate', () => {
  // On macOS, re-create window when dock icon is clicked
  if (BrowserWindow.getAllWindows().length === 0) {
    createWindow();
  }
});

// Cleanup on quit
app.on('before-quit', () => {
  quitting = true;
  if (tray) {
    tray.destroy(); // otherwise the icon lingers in the tray until the mouse passes over it
    tray = null;
  }
  if (dotnetProcess) {
    console.log('Terminating .NET process...');
    dotnetProcess.kill();
    dotnetProcess = null;
  }
});

// Handle uncaught exceptions
process.on('uncaughtException', (error) => {
  console.error('Uncaught Exception:', error);
});
