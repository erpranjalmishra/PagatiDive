# PagatiDive 5.1 for Windows

PagatiDive is an independent desktop assistant built on the MIT-licensed [Freefall project](https://github.com/walidboulanouar/freefall/tree/67d375713405aab12cea4bc5eadab121d822af71). It includes a new Windows engine and an optional Freefall client. It has no affiliation with OpenAI.

## Live fixes in 5.1

Close your previous copy. Run PagatiDive-5.1.exe from File Explorer. This version is unsigned. You can test locating a control without an API key by selecting Local commands and entering **Find Windows icon**.

For a Live session, choose **Live** and check the screen you are sharing. A Gemini key with Live access is required. Use **Start Live Guide** for questions and pointing. If you need input, select Drive first, enable the Live Drive option and approve each action separately.

- **Listening** means you can speak. **Speaking** means mic transmission is blocked, including the short interval after playback ends. If you want to interrupt, click Quiet and wait for Listening. You can still send a typed follow-up.
- For more control, enable **Hold to talk instead of hands-free** before starting Live. Hold the button on the Live bar, wait for Listening, speak, then release. With this setting the mic is closed between presses. With either setting audio from other people in the room can be heard when the microphone is open.
- Say **Where is the Windows icon?** or enter **Find Windows icon** with Type. Screen changes alone cannot trigger a new request. Drawings require a location or drawing request. English, Hindi and common Hinglish phrases are recognized by the local drawing filter. Each request can show one batch of up to five marks. **Clear** dismisses the batch. Click **Marks on** to switch to **Marks off** if you want no illustrations. Approval prompts can still show the proposed click position.
- A named control can be located without coordinates. Incomplete marks are skipped separately. A missing or invalid destination cannot authorize a guessed click. A regular vision request can ask the same provider to correct an unusable location once using the same frame. That extra request can incur provider charges. No desktop operation is repeated by this correction.
- For voice replies, Live checks for microphone activity and recognized words. If the provider sends a reply before it transcribes speech, PagatiDive briefly holds the reply. If recognition fails, use **Type**. If other audio is playing on the PC use Hold to talk or headphones.

## Precise targeting and typing

PagatiDive now checks which edge holds the Windows taskbar and where Windows reports the Start button. The pointer and overlay use physical screen pixels at the current display scale. Your Start button can shift as apps open. PagatiDive looks up the button again and checks the target before clicking. The status line shows the display, scaling and taskbar edge. Settings → Details shows the measured Start position when available.

### Quick test

1. Close the previous version and double-click PagatiDive-5.1.exe in File Explorer. Select **Drive** and **Local commands**. Choose **Primary display · Windows** in Settings for the taskbar and other visible apps.
2. Enter **Find Windows icon**. Check the mark on the taskbar. Try **Click Start** and review the target before approving. If the taskbar is hidden, reveal it first.
3. For apps, try **Find Chrome on the taskbar**. If several visible controls match, check the numbers on the screen and say or enter **Click match 1** for the first one. Try **Click File** inside the active app. Some taskbars and custom apps do not publish all names.
4. For typing, click a blank text field in a regular app. Press **Ctrl + Shift + Space** to bring up PagatiDive. Send **Type hello Pragati**. Confirm only if the right app is named. Then try **Press Ctrl+A** and **Type नमस्ते** as separate commands. The last step replaces the selection. Check the intended field before each command.
5. To use a precise position, **Click pixel 450 320** means 450 physical pixels to the right and 320 down from the primary screen's top-left corner. Use your own coordinates. Check the proposed point before accepting. **Click 50 40** still uses percentages. Use **Esc twice** to stop an active task.

Explicit Drive commands for clicks, typing and shortcuts can run locally even with an AI provider selected. A selected window limits input to that window. To switch apps or use a Windows shortcut such as **Press Win+E**, use the primary display. Other examples include **Press Ctrl+Shift+S**, **Press F5** and **Press Alt+Tab**. Use one shortcut at a time. Guide and Preview do not operate the PC.

Windows can block simulated input, including on protected desktops and in some apps. If Windows reports code 5, run this build normally in your signed-in desktop and try a regular, non-elevated app. Some standard text fields and buttons support direct editing or activation even when global input is unavailable. Check what was applied before repeating any command. Privileged prompts, consoles and Ctrl+Alt+Delete are outside this build's supported controls.

## Interface and voice

The opening bar expands from an animated voice notch. Settings has its own dark page with rounded dropdowns, text fields and switches. Speak uses a compact animated voice prompt. The green Live button opens a separate sharing dialog. The main model picker continues to control ordinary tasks.

## Start here

1. Extract the ZIP and double-click PagatiDive-5.1.exe. This unsigned x64 development build targets Windows 10 or 11 with .NET Framework 4.8. Run it normally from your unlocked Windows account. Close the older launcher first.
2. Keep **Drive** and **Local commands** selected. Enter **Open Notepad**, press Enter and review the prompt. This test needs no API key, Python, Freefall, screen capture or local server.
3. For voice control select **Enable Hey Dive**. Say **Hey Dive**, wait for the tone and say **Open Calculator**. If it heard you correctly, say **Run task** when prompted. Otherwise say **Cancel**.
4. For a visual test, type **Show grid**. Click **Clear marks** or press Esc twice to remove it.
5. Select the gear, then **Test capture** to check your primary display. This reads one frame locally and discards it. For a narrower view, select a window in **Screen access** before testing. Keep that window restored on the main monitor. Some accelerated or protected windows return blank or incomplete images. The app stops if capture fails or a uniform frame is detected.

## Find controls without screen sharing

Focus an app, press Ctrl + Shift + Space and choose Local commands with Drive or Guide. Type "Find Settings", "Highlight Save" or "Where is the Search button?" and press Enter. You can use Speak for supported voice commands. No provider is required. PagatiDive first searches the target's Windows UI Automation tree on the PC. Only labels and geometry for visible controls are used. It can draw up to four numbered boxes and follow their positions until dismissed or the foreground app changes. It does not request password contents. Clear marks or press Esc twice to remove them.

Some apps, images and games do not expose labeled controls. A menu may disappear if it loses focus. When using a regular vision model a failed local search can continue through a separate screen-sharing prompt. With Local commands it simply stops.

## Live voice and video

1. Select Guide for explanation and drawing. Use Drive only if you want the option to review proposed input. Choose one window or the entire primary display under Settings. Confirm the target beside the key prompt.
2. Select Live. Supply a [Google AI Studio API key](https://aistudio.google.com/apikey) with Gemini Live access here or through GEMINI_API_KEY. A key for a different provider does not enable this feature. No key is distributed with the app.
3. Choose microphone and spoken replies independently. Headphones help prevent echo. For a silent session, disable both and use Type on the live bar. Approval opens a direct Gemini Live 1 WebSocket. Frames of the selected view, your request, custom instructions and any enabled microphone audio are sent to Google. Live streams independently of regular model settings. It does not send your local task history. Google usage charges and provider data policies apply. Close private documents and unrelated sensitive windows before sharing.
4. Ask "Show me where to turn on dark mode. Mark the next button while you explain." For a requested illustration the model can outline, point, draw arrows and freehand lines, and add labels. Marks may be inaccurate and depend on the provider returning valid coordinates. The transparent overlay does not edit your content.
5. Use Mute to pause microphone sharing, Quiet for captions instead of spoken answers, Type for another question, Clear for annotations and Pause to suspend new audio and video input. Network data in flight may still arrive. Stop or double Esc ends the session. Sessions are capped at ten minutes. A paused connection can still count towards provider usage.
6. Live starts in guide-only mode. For reviewed input, select **Drive** before opening **Live**, check **Enable Live Drive for clicks, shortcuts and typing**, then select **Start Live Drive**. Every proposed desktop action needs on-screen approval. Do not authorize unexpected input or leave it unattended.

This independent implementation sends updated JPEG frames at up to about one per second and streams microphone PCM in short chunks. Live shares the selected view during the session with proactive video responses disabled. It waits for a typed or spoken request before replying. It does not reproduce OpenAI's internal models, frame rate, infrastructure or performance. Ordinary providers still use a separate step-by-step loop. Latency, quotas, network quality, visible windows and microphone access affect the experience.

## Controls

- Drag the top bar to reposition the panel. The chevron toggles compact view. Use the taskbar or Ctrl + Shift + Space to return while the app is open. If that shortcut is in use, choose a different one in settings. Select the plus button for a fresh task and to clear recent conversation. Minimize keeps the app running. The X closes it when idle.
- Use Enter to submit or Shift + Enter for a new line. Press Speak for dictation. To disable the wake phrase, click Hey Dive on or say Stop listening when waiting for it. Voice activation can respond to anyone nearby. Enable it only in a trusted space.
- While working, use **Stop** or press **Esc twice** within a second. Choose **Edit** or **Speak** on the small toolbar to interrupt and give new directions. Your shortcut also interrupts an active task. With wake mode enabled, try saying Hey Dive again during a task, or Stop Dive. Completed actions are not undone. A review window must be dismissed or declined before continuing.
- **Pause** and **Resume** are for Drive tasks. Movement or typing while the AI is choosing a step can pause the task. If an action is already being performed it may still finish. Some changes of focus stop it. Use Stop to cancel. Do not rely on mouse movement as an emergency stop.
- Basic voice uses Windows English speech recognition. If free-form local dictation is missing, a limited English command list is used. Check Windows microphone permissions for desktop apps, your default input and the installed language pack. The optional online dictation setting may send command audio to Microsoft. Wake and stop commands stay local.
- Spoken confirmation is limited to short local app launches and scrolling in full-display Drive. Other tasks and individual AI input actions require on-screen approval. Review the exact target and proposed action. Closing an action prompt or letting it expire declines it.

## Modes

**Drive** moves your real pointer and types into the foreground app. For app switching and opening apps choose Primary display. To act in one app select a window under Screen access. PagatiDive checks its identity, position and focus. Switch back to Primary display to allow app launches. Some shortcuts can still open other windows. Never leave the assistant unattended.

**Guide** explains a screen or can highlight a target using a circle, arrow, box or note. **Preview** asks for a plan without applying input. Both can use screenshots with a selected AI provider. Local drawing requests are shown immediately. Try these commands on the primary display.

- Point to the center
- Box 15 25 65 70
- Arrow 20 25 50 50
- Note Check the title first
- Clear marks

Coordinates are percentages from the top left. The grid marks 10 percent intervals. Annotations are temporary and do not change the files in your apps.

**Background** preserves the legacy Freefall integration for one app. Only this optional mode requires [Freefall for Windows x64 v0.3.0](https://github.com/walidboulanouar/freefall/releases/tag/v0.3.0) installed in Program Files. It can share multiple windows of the selected process. It uses a private connection on a free port. If Windows.Graphics.Capture returns 0x80070005, choose Drive or Guide and select a specific window in settings. Those modes use PrintWindow for one window and Windows desktop capture for the primary screen. They do not require port 8765 or the old capture client. A failure in one-window mode never authorizes a full desktop capture.

## Examples

With Local commands use a single request at a time. Try Open Paint, Open Downloads, Open https://example.com, Scroll down, Next tab, Switch app, Press Ctrl+F, Type hello, Zoom in, Click 50 40, Drag 25 50 to 60 50, or Undo. For Click or Scroll without coordinates, move the pointer to the target during the short countdown. Use Shift + Enter for a line break. Enter or Tab in a typing request may submit a form or change focus. The built-in launch list covers common Windows apps, folders and HTTPS websites. Apps installed in custom locations may need to be opened manually.

For screen questions or several steps, click Local commands and choose a provider. Click **Model & API** and enter an actual vision model ID available to your account. Use a supported API key or your Windows provider variable. Example IDs are editable. Local servers must already be running with an image-capable model. Try Guide with “Where is the search button? Point to it.” Follow up in Drive with “Click that search button.” A Drive request can take up to 12 model turns. Verify responses and each action. Some apps restrict automation.

Provider options include OpenRouter, OpenAI GPT, Anthropic Claude, Google Gemini, Ollama, LM Studio, vLLM, DeepSeek, Vercel AI Gateway and OpenAI-compatible servers. Provider support depends on image input, the API format and a model that follows the requested action format. An API account and usage charges may be required. This app has no connection to your ChatGPT subscription. Keys entered in settings remain in memory for the current session.

## Data and limitations

An approved AI request can send screen images, request text, custom instructions and recent conversation to your chosen service. Hide sensitive content before using it. Only use endpoints you trust. Disable recent context or use the plus button to clear it. The native engine keeps up to three short request and result pairs for follow-ups in memory. Model changes clear them. Settings last for one session. Local commands do not send frames to a model. An explicit website launch still opens a browser.

Outside Live, tasks use completed voice requests and individual frames. Edit interrupts the current request and lets you change directions. It cannot control locked or protected desktops. Never authorize an unexpected action. Model guidance can be wrong. Keep passwords, payments and sensitive submissions under your own control.

## Source and verification

The source archive includes upstream Freefall, local changes, client sources and build scripts. Build with Windows PowerShell, Windows 10 or 11 SDK metadata, .NET Framework 4.8, System.Speech and WPF installed. From the source root run

    & .\clients\pagatidive\build.ps1

The result is clients\pagatidive\build\PagatiDive.exe. Run it with --self-test from an empty writable test directory. The test first checks accessibility labels in its own window. It creates an off-screen Windows test control and sends its synthetic image to a loopback HTTP fixture. It also checks voice grammar, model parsing, multi-step decisions, approval denial, stopping, annotation geometry, invalid commands and dry-run isolation. A separate in-memory WebSocket fixture checks frame cadence, audio packets, fragmented replies, captions, simultaneous marks, pausing and stopping. The self-test simulates desktop input and uses artificial sound packets to check speaker feedback protection, a delayed transcript, unrequested drawing suppression, mixed valid and invalid marks, and named controls with missing coordinates. It also checks keyboard packets, display scales, taskbar placement and Start correction when Windows publishes a button rectangle. The separate tests/InputCheck.cs developer test uses actual practice windows to verify Unicode editing, Ctrl+A, replacement text and button clicks in two windows. The test does not verify live provider access, latency or microphone and speaker hardware. No personal screen, microphone or paid service is required. For the optional Freefall client see the separate Python tests in clients\pagatidive.

## Implementation references

- [How OpenAI built Skydive](https://openai.com/index/meet-skydive/)
- [Windows UI Automation property lookup](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/find-a-ui-automation-element-based-on-a-property-condition)
- [Gemini Live audio, transcription and video](https://aistudio.google.com/docs/live-api/capabilities)
- [Gemini Live WebSocket protocol](https://aistudio.google.com/docs/live-api/get-started-websocket)

## Design references

The Windows controls are informed by the [Skydive product guide](https://learn.chatgpt.com/docs/features/skydive) and [OpenAI Help Center](https://help.openai.com/en/articles/20001745-using-skydive-on-mac-and-windows). PagatiDive has its own interface, models and execution engine.
