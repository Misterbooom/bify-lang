# BifyLang Syntax Highlighting for JetBrains Rider

This directory contains a TextMate bundle (`bify.tmbundle`) that adds syntax highlighting, `//` line comment toggling (`Ctrl+/`), bracket matching, auto-closing pairs, and indentation rules for `.bify` files in **JetBrains Rider** (and any TextMate-compatible editor such as VS Code).

## Setup in JetBrains Rider

1. Open **Settings** (`Ctrl+Alt+S` on Linux/Windows, `Cmd+,` on macOS).
2. Navigate to **Editor → TextMate Bundles**.
3. Click **`+`**, select the `tools/syntax/bify.tmbundle` folder in this repository, and click **Apply / OK**.

Open `Examples/hello.bify` or `tools/syntax/bify.tmbundle/Examples/showcase.bify` to verify highlighting.

## Troubleshooting

- **Files still appear as plain text:** If `.bify` was previously associated with the **Text** file type in Rider, open **Settings → Editor → File Types**, select **Text** (or **Auto-detect file type by content**), and remove `*.bify` from its registered patterns so the TextMate bundle takes precedence.
- **Colors match your Rider theme:** Scopes follow standard TextMate naming (`keyword.control`, `storage.type.primitive`, `storage.modifier`, `entity.name.function`, `constant.numeric`, `comment.line.double-slash`, etc.), so colors adapt automatically to your active Rider color scheme.
