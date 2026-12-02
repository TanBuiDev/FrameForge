# Phaseframe Studio — editable visual assets (v2)

This is the future visual identity for FrameForge. Native WPF resources are authoritative; SVGs are matching editable artwork for external design tools, not runtime bitmap backgrounds. No screenshot, raster texture, embedded font, camera photo or external dependency is required.

- Colors.Light.xaml / Colors.Dark.xaml: complete theme dictionaries, identical keys including all legacy color keys; switch exactly one.
- PhasePatterns.xaml: four vector DrawingBrush resources with transparent base; layer over theme gradients.
- PhaseIcons.xaml: 17 editable StreamGeometry icons.
- PhaseStyles.xaml: opt-in helpers, intentionally do not override existing controls until UI integration.
- Vectors/: editable SVG equivalents of decorative layers; do not use WPF Image.Source for SVG without a renderer.
- design-tokens.json: design/tooling reference; XAML is runtime authority.

Resources are staged, not activated. Integration instructions: docs/FrameForge_Phaseframe_UI_Implementation.md.

Implementation-only: assets are final for the approved UI direction. Reuse these native resources; do not invoke image generation or create new concept art. Implement and test the actual WPF application as directed in the implementation contract.
