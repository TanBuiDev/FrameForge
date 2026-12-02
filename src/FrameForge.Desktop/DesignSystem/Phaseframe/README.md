# Phaseframe Studio — editable visual assets (v2.1)

This is the future visual identity for FrameForge. Native WPF resources are authoritative; SVGs are matching editable artwork for external design tools, not runtime bitmap backgrounds. No screenshot, raster texture, embedded font, camera photo or external dependency is required.

- Colors.Light.xaml / Colors.Dark.xaml: complete theme dictionaries, identical keys including all legacy color keys; switch exactly one.
- PhasePatterns.xaml: five vector DrawingBrush resources with transparent base; layer over theme gradients.
- PhaseIcons.xaml: 33 editable StreamGeometry icons.
- PhaseStyles.xaml: opt-in native templates for buttons, choices and segments, plus input and layout helpers; intentionally do not override existing controls until UI integration.
- Vectors/: editable SVG equivalents of decorative layers; do not use WPF Image.Source for SVG without a renderer.
- design-tokens.json: design/tooling reference; XAML is runtime authority.

Resources are staged, not activated. Integration instructions: docs/FrameForge_Phaseframe_UI_Implementation.md.

2.1 adds paired theme halos/veils and selection tokens, a decorative glass-frame vector, playback/timeline icons, reusable control states and concrete layer recipes. See section 8 of the implementation contract. Static effects by default; optional motion requires reduced-motion handling. No Windows build or visual validation has been performed for the staged resources.
