# Phaseframe Studio — Visual Assets (v2.1)

Native WPF visual design system for FrameForge. Native WPF resources are authoritative; SVGs under `Vectors/` are matching editable artwork for external design tools, not runtime bitmap backgrounds.

- `Colors.Light.xaml` / `Colors.Dark.xaml`: complete theme dictionaries with identical keys; switch exactly one at a time via `ThemeAndLocalizationManager`.
- `PhasePatterns.xaml`: vector `DrawingBrush` resources with transparent base layered over theme gradients.
- `PhaseIcons.xaml`: 33 editable `StreamGeometry` icons.
- `PhaseStyles.xaml`: native templates for buttons, choices, segments, panels, inputs, and layout helpers.
- `Vectors/`: editable SVG equivalents of decorative layers.
- `design-tokens.json`: design/tooling reference; XAML is runtime authority.

Static effects are enabled by default; optional motion respects system Reduced Motion settings, and decorative overlays hide automatically in High Contrast mode.
