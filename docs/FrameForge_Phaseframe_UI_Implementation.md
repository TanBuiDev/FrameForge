# FrameForge — Phaseframe Studio UI 2.0

Status: design resources staged; no live UI replacement yet. This document is the implementation contract for the coding agent. Preserve all existing multimedia behavior. The approved direction combines a dark studio timeline with a light productivity workspace and dark signature navigation. The screenshots are layout/visual inspiration, not a source of runtime controls, text, or fake data.

## 0. Mandatory execution gate — implement, do not generate images

The owner has approved Phaseframe Studio. This is an implementation-only task. Do not call image generation/editing tools, create additional design concepts, generate background art, mockups or synthetic screenshots, or regenerate any existing visual asset. The required visual resources are already checked in (see section 3). Use them directly in actual WPF XAML/C#; adjust existing native vector geometry and brushes if necessary. No raster generation or external design dependency is needed.

Start with current main checkout, baseline build/test, then integrate resources and change actual Views, ControlTemplates, bindings and theme logic as specified below. Do not end the task with a plan, image, asset pack, design document, or code pasted in chat. The deliverable is working application source committed on main, with local build/test evidence and honest reporting of remaining blockers. Screenshots are permitted only as real captures of the running app for validation, not AI-generated mockups. If one visual detail is not feasible, use the closest native XAML solution and continue the implementation. Do not spend time redesigning the approved visual direction.

## 1. Execution constraints

Work only on main; no new branch, PR, fork or worktree. Inspect git status, preserve user changes, fetch origin main and fast-forward only when safe. Never reset/force-push, change visibility, modify upstream subtrees or create/run GitHub Actions. Build/test on local Windows. Commit tested changes on main and non-force push only if authorized and appropriate to remote visibility; report blockers. Current design resources do not change application behavior. Read AGENTS.md and Smart Cut & Split implementation spec. Do not reimplement media algorithms as part of redesign. Actual checkout may be newer than surveyed commit 33eac1d; adapt bindings to current code.

## 2. Visual language

Phaseframe Studio uses angled split-frame geometry, graphite/citron/mineral violet, translucent geometric overlays, restrained glow, clear hierarchy. Light: pale lavender/white canvas with a deliberately dark branded sidebar and import hero. Dark: charcoal/violet layered panels, same citron primary action. Timeline and media viewport retain dark editing surfaces in both modes. Use the actual existing FrameForge logo/icon assets if available; do not redraw, replace or claim a trademark registration. No Pro/upsell, project/cloud sync, search, analytics, decorative dummy graphs or fictional GPU statistics unless functionality exists. Do not recreate screenshot text or numbers as hardcoded data.

Typography: Segoe UI Variable / Segoe UI, Cascadia Mono / Consolas for timecodes/bytes; headings 26 DIP, section 16, body 14, caption 12. Spacing 4/8/12/16/24/32; radius 6/10/12. One strong citron action per task; use dark foreground on citron in both themes. Violet for links, timeline markers and secondary visual emphasis. Colors are not the only indicator of selection, errors or progress.

## 3. Resources supplied — use directly, not redraw

Path: src/FrameForge.Desktop/DesignSystem/Phaseframe/
- Colors.Light.xaml and Colors.Dark.xaml: full replacements for current Tokens/Colors.*; same legacy keys plus Phase* resources. All brushes editable, no images.
- PhasePatterns.xaml: PhaseHeaderPatternBrush (wide diagonal geometry), PhaseImportPatternBrush (corner ribbons), PhaseSidebarPatternBrush (bottom accent), PhaseAccentPatternBrush (CTA right edge). DrawingBrush Viewbox uses design units and relative viewport; use separate overlay layer, no input interception. Adjust overlay opacity/height where necessary; do not place text over busy pattern.
- PhaseIcons.xaml: Path data PhaseIconCompress/Cut/Convert/Queue/History/Settings/Folder/Import/Play/Pause/Target/Check/Plus/Chevron/Home/Clock/Layers.
- PhaseStyles.xaml: optional keyed styles for panels, overlay layers, icons and on-dark labels.
- Vectors/*.svg: editable corresponding art for design tooling; use XAML at runtime, not rasterized screenshots.
- design-tokens.json: tooling/layout reference. Preserve official XAML colors when synchronizing.

Brush roles:
| Surface | Background | Foreground |
|---|---|---|
| Workspace | PhaseCanvasGradientBrush | TextPrimaryBrush |
| General card | SurfaceBgBrush or PhasePanelGradientBrush | TextPrimaryBrush |
| Sidebar (both themes) | PhaseSidebarGradientBrush | PhaseSidebarTextBrush / PhaseSidebarMutedBrush |
| Header | PhaseHeaderGradientBrush + PhaseHeaderPatternBrush | TextPrimaryBrush, reserve left text safe zone |
| Drop zone (both) | PhaseImportGradientBrush + PhaseImportPatternBrush | PhaseOnDarkBrush / PhaseOnDarkMutedBrush |
| Primary action | PhasePrimaryGradientBrush or AccentBrush | AccentTextBrush |
| Timeline | PhaseTimelineBgBrush | PhaseTimelineRulerBrush, PhaseSegmentTextBrush |
| Selected segment | PhaseSegmentSelectedFillBrush | PhaseSegmentTextBrush + PhaseSegmentSelectedBorderBrush |
| Focus | PhaseFocusBrush on regular canvas; citron on dark fixed surfaces | visible outline |
Use PhaseLinkBrush rather than citron text on light canvas. Use semantic Success/Warning/Danger keys on their corresponding soft backgrounds. Chart/preview values must be derived from model; mark estimates and show empty states.

Example native WPF composition (outer border rounded, pattern overlay is decorative; clip rounded corners with RectangleGeometry/VisualBrush or template clip if overlay spills; ClipToBounds alone is rectangular):

```xml
<Border CornerRadius="12" Background="{DynamicResource PhaseImportGradientBrush}">
    <Grid ClipToBounds="True">
        <Border Style="{StaticResource PhasePatternLayerStyle}"
                Background="{DynamicResource PhaseImportPatternBrush}" Opacity="0.68" />
        <StackPanel Margin="24" HorizontalAlignment="Center" VerticalAlignment="Center">
            <Path Style="{StaticResource PhaseIconPathStyle}"
                  Data="{StaticResource PhaseIconImport}"
                  Stroke="{DynamicResource PhaseBrandMineralVioletBrush}" Width="32" Height="32"/>
            <!-- Existing localized label and existing file-picker command go here. -->
        </StackPanel>
    </Grid>
</Border>
```

## 4. Theme integration (critical)

Existing App.xaml merges Tokens/Colors.Light.xaml and existing ThemeAndLocalizationManager.ApplyTheme swaps Colors.* via ReplaceMergedDictionary. Current prefixes are DesignSystem/Tokens/Colors. and Localization/Strings. Keep existing ThemePreference enum/settings and localization workflow. Choose the simplest approach: replace the content of the existing Tokens/Colors.Light.xaml and Dark.xaml with supplied dictionaries (then eliminate duplicated runtime copies or explicitly treat staged source as archival); alternatively change BOTH initial URI in App.xaml and ThemePrefix/ApplyTheme URIs to DesignSystem/Phaseframe/Colors.*. Never merge both color sets at once. Use exactly one theme dictionary, preserve its index rather than append; construct new dictionary before removing old to avoid broken UI on load failure. Merge PhasePatterns.xaml, PhaseIcons.xaml and PhaseStyles.xaml exactly once in App.xaml (shared, not theme-swapped). WPF SDK implicit Page items: avoid duplicate Page Include. Use DynamicResource for colors/brushes that change at runtime and StaticResource for invariant geometry/styles. Ensure custom ControlTemplates and popup backgrounds update after switch. Check System mode follows Windows light/dark while app running; register/unregister SystemEvents.UserPreferenceChanged if needed, marshal to dispatcher; retain explicit user theme choice. Handle high contrast with readable system fallback/reduced decorative layers, no custom caption issues. Respect reduced motion / SystemParameters.ClientAreaAnimation. No continuous GPU-heavy animation, no full-window bitmap blur, no animated shader. Use optional 120–180 ms opacity/translate transitions on small decorative layers only; no animation of full-screen blur or layout.

For fixed dark sidebar/hero/timeline in Light mode do not inherit light TextPrimaryBrush. Set explicit on-dark tokens for every label, icon, tooltip/context menu as appropriate. Preserve native title bar or use WindowChrome correctly; no fake window controls; verify drag, resize, maximize, snap and keyboard system menu.

## 5. Layout by page

Shell: collapsible sidebar 216 DIP expanded/60 collapsed; logo, localized nav icons with labels, active selection citron with check/indicator, queue count only when nonzero. Top command bar ~52 DIP for real context actions, bottom status ~28 DIP for real FFmpeg/hardware/job status. Main content uses Grid star/min widths; at <1280 DIP collapse inspector into expandable panel / vertical stack. Min window 920x620, no clipped actions; preserve scrolling and sticky action row. Use tooltips on icon-only controls. No duplicate active navigation bars. Header ribbon decorative on right, title text clear on left.

Compress: left workspace file picker/drop, selected file list, real preset cards and strict target chips (10/20/25/50/100 MB/custom), FPS, resolution, hardware, audio, folder, advanced options. Right inspector with actual media thumbnail if available, source/estimated bytes, bitrate/FPS/resolution, derived reduction percentage; no chart without defensible samples. Bottom action bar binds existing start/queue/cancel commands. Honor Antigravity preset audio-off default and strict <20,000,000 bytes. No mock project counters.

Cut & Split: large preview with actual playback controls and timecode, compact source panel, central timeline below with ruler, thumbnails only when generated, waveform only when available, segment blocks and selection, playhead, zoom, list/keyboard editing fallback. Right inspector export container/codec/resolution/FPS/hardware, track selection, naming, output folder, estimated parts and bytes. Lower controls for size/time/count, manual range, lossless/smart/exact/encode as implemented, sticky actions. Strict cap must not be represented as ±5% permission to exceed; estimates may be approximate but validated outputs must remain below hard limit. Use current Smart Cut & Split spec and actual implementation. If module not yet present, do not create placeholder commands pretending to implement it; complete that module per separate spec first or report scope gap.

Convert: reuse file/preset/export inspector and actions; preserve codec compatibility warnings. Queue: virtualized list with real state/progress, cancel/retry/remove and priority existing controls. History: real outputs, search/filter only if implemented, open file/folder and multi-output if supported. Settings: light/dark/system selector with immediate preview and persistence, language, FFmpeg paths, output/defaults; keep all settings. Future AI tools use same shell, panels, inspector, progress and tokens.

## 6. Implementation map

Known current files: App.xaml (view DataTemplates/resources), Services/ThemeAndLocalizationManager.cs, Views/MainWindow.xaml (shell), Views/CompressView.xaml, DesignSystem/Styles/Controls.xaml, Tokens/TypographyAndSpacing.xaml, ViewModels/MainViewModel.cs, Localization/Strings.vi.xaml and Strings.en.xaml. Discover exact names of newer Cut/Split view and VM in current checkout. Keep command and data bindings, converter behavior, DI, services, persistence and cancellation. Add reusable shell/inspector/drop zone/status components only where reuse saves duplication. Style all WPF inputs: Button, RadioButton, CheckBox, ComboBox incl Popup/ComboBoxItem, TextBox, Slider, ScrollBar, ProgressBar, TabControl, DataGrid/ListView and ToolTip; cover focus, hover, selected, disabled, validation and keyboard. No hard-coded theme colors in views, no screenshots as backgrounds. Reuse existing WPF styles and enhance templates rather than reimplementing the app. Keep icons as Path Data; use automation names and localized tooltips. Decorative paths IsHitTestVisible=False. Check drawing clipping, pixel snapping, resize, 100–200% DPI. Do not add graphics dependencies for vectors.

## 7. Acceptance and tests (local only)

1. Baseline build and tests before modifications. Build Release, run all unit/integration tests in FrameForge.slnx; record exact commands and results. Validate XAML compilation and resource resolution, no missing keys or binding errors.
2. Run WPF on Windows; verify Light, Dark, System hot-switch (including controls already open and persisted preference), Vietnamese/English, keyboard focus/tab navigation, 920x620 and 1280x720/1536x1024/1920x1080 at 100/125/150/200% DPI; check text contrast, selected/disabled controls, overflow and no clipped primary actions. Capture actual screenshots locally; don't commit private source media.
3. Test empty, loaded, processing, completed, error/cancel states on Compress, Convert, Queue, History, Settings, Cut/Split when available. Verify all existing bindings/actions and output behavior; no media regression. Verify actual timeline/player behavior, no fake data.
4. Check performance while FFmpeg active; decorative layer not intercepting drag/drop, no perpetual animation or unnecessary GPU use; validate high contrast and reduced motion.
5. Update docs/DESIGN_SYSTEM.md to reflect adopted system after integration and add internal UI test report. Make future components reuse Phaseframe tokens. Preserve official branding assets and legally required notices. Commit only verified changes on main and report commit SHA, test results, screenshots, known limitations; non-force push as permitted. No GitHub Actions.

Do not confuse these design assets with a completed UI implementation. Do not claim Windows build or tests passed without actually running them.
