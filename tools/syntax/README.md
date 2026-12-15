# BifyLang Syntax Highlighting for JetBrains Rider

This directory contains a TextMate bundle (`bify.tmbundle`) that adds syntax highlighting, `//` line comment toggling (`Ctrl+/`), bracket matching, auto-closing pairs, and indentation rules for `.bify` files in **JetBrains Rider** (and any TextMate-compatible editor such as VS Code).

## Setup in JetBrains Rider

1. Open **Settings** (`Ctrl+Alt+S` on Linux/Windows, `Cmd+,` on macOS).
2. Navigate to **Editor → TextMate Bundles**.
3. Click **`+`**, select the `tools/syntax/bify.tmbundle` folder in this repository, and click **Apply / OK**.

Open `Examples/hello.bify` or `tools/syntax/bify.tmbundle/Examples/showcase.bify` to verify highlighting.

## Color Scheme (optional)

`BifyDark.icls` uses a Visual Studio Dark-inspired palette. Import it via **Settings → Editor → Color Scheme → ⚙ → Import Scheme → IntelliJ IDEA color scheme (.icls)** and select **Bify Dark**. It is based on Darcula and overrides **Language Defaults**, so other languages that fall back to defaults pick up the same palette.

## Troubleshooting

- **Files still appear as plain text:** If `.bify` was previously associated with the **Text** file type in Rider, open **Settings → Editor → File Types**, select **Text** (or **Auto-detect file type by content**), and remove `*.bify` from its registered patterns so the TextMate bundle takes precedence.
- **Colors match your Rider theme:** Scopes follow standard TextMate naming (`keyword.control`, `storage.type.primitive`, `storage.modifier`, `entity.name.function`, `constant.numeric`, `comment.line.double-slash`, etc.), so colors adapt automatically to your active Rider color scheme.
