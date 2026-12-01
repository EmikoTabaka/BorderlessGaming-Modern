# How to Translate & Add Custom Languages (Community / Fan Translations)

All built-in and community language packs for **Borderless Gaming Modern** live cleanly as plain JSON files inside the `Languages/` folder.

> **🇬🇧 English** | **🇵🇱 [Wersja polska poniżej](#jak-przetłumaczyć-program-i-dodać-własny-język)**

---

## 🇬🇧 English Guide

### 1. Where to Put Your Translation File
You can place `.json` translation files in **either** folder:
1. **Built-in folder (next to `BorderlessGaming.exe`):** `<AppFolder>\Languages\`
2. **User override folder (survives app updates & works in read-only installs):**
   - Standard mode: `%LocalAppData%\BorderlessGamingModern\Languages\`
   - Portable mode (`portable.flag`): `<AppFolder>\data\Languages\`

If the same language code exists in both folders, the **user folder overrides** the built-in file automatically.

### 2. Creating a New Language Pack (Step-by-Step)
1. Open `en.json` inside `Languages/` and make a copy named with a short lowercase code (1–16 characters, starting with a lowercase letter or digit, using only lowercase letters, digits, `-`, or `_`, e.g., `pt-br.json`, `uk.json`, `cs.json`, `tr.json`).
2. Update the `_meta` header at the top of your copy:
   ```json
   "_meta": {
     "code": "pt-br",
     "name": "Português (BR)",
     "locale": "pt-BR",
     "author": "YourName"
   }
   ```
   - `code`: short identifier matching your filename (without `.json`; max 16 characters, matching `^[a-z0-9][a-z0-9_-]{0,15}$`).
   - `name`: display label shown in **Settings → Interface Language**.
   - `locale`: BCP-47 culture tag used for date/time formatting and plural rules (e.g., `pt-BR`, `cs-CZ`, `uk-UA`).
   - *(Optional)* Even if you omit `_meta`, the app still loads the `.json` file automatically using the filename as its code.
3. Translate all string values on the right side of `:`, **without** renaming any JSON keys on the left side.
4. Preserve all `{placeholders}` inside strings verbatim:
   - UI & notifications: `{version}`, `{error}`, `{name}`, `{action}`, `{count}`, `{0}`
   - Profile & validation errors: `{path}`, `{actual}`, `{expected}`, `{index}`, `{mode}`, `{original}`, `{clamped}`, `{monitor}`

### 3. Strict JSON Rules & Safe Fallback Behavior
- **Save as UTF-8 (without BOM).**
- **Standard JSON only:** do **NOT** add `//` or `/* */` comments, and do **NOT** leave trailing commas after the last item in `{ ... }`.
- **Partial translations work cleanly:** any missing key automatically falls back to `en.json` at runtime, so unfinished community translations never show raw key IDs.
- **Fault-tolerant loading:** if a custom `.json` file contains a syntax typo, the app safely skips that broken file without crashing.

### 4. Testing Live (No Rebuild Required!)
1. Open **Borderless Gaming Modern → Settings → Open Languages Folder**.
2. Drop or edit your `.json` file and save it.
3. Close and reopen **Settings** — the language list refreshes automatically! Select your language and the entire UI + tray menu updates immediately.

### 5. Contributing Your Translation to GitHub
Want to include a new language officially or refine machine-assisted strings in one of the built-in packs (`DE`, `ES`, `FR`, `IT`, `JA`, `KO`, `RU`, `SL`, `ZH-CN`, `ZH-TW`)? Native-speaker improvements are warmly welcome!
- Open a Pull Request (putting your name/handle in `_meta.author`) or attach your `.json` file in a [GitHub Issue](https://github.com/EmikoTabaka/BorderlessGaming-Modern/issues).
- Built-in languages are automatically checked by `LocalizationParityTests` (`dotnet test BorderlessGaming.Tests/BorderlessGaming.Tests.csproj -c Release -m:1`) to guarantee 100% key and placeholder parity with `en.json`.

---

<a id="jak-przetłumaczyć-program-i-dodać-własny-język"></a>
## 🇵🇱 Polska instrukcja (Dla autorów i poprawiających tłumaczenia)

### 1. Gdzie wrzucić plik z tłumaczeniem?
Program automatycznie skanuje dwa miejsca:
1. **Główny folder języków (obok `BorderlessGaming.exe`):** `<FolderAplikacji>\Languages\`
2. **Folder nadpisań użytkownika (nie ginie przy aktualizacjach i działa nawet w `Program Files`):**
   - Tryb zwykły: `%LocalAppData%\BorderlessGamingModern\Languages\`
   - Tryb przenośny (`portable.flag`): `<FolderAplikacji>\data\Languages\`

Jeśli w obu folderach jest ten sam kod (np. `pl.json`), wersja z **folderu użytkownika ma pierwszeństwo** — dzięki temu możesz łatwo poprawić gotowe tłumaczenie bez ruszania oryginału.

### 2. Jak dodać nowy język krok po kroku
1. Skopiuj `en.json` z folderu `Languages/` i nazwij kopię krótkim kodem małymi literami (1–16 znaków, zaczynając od małej litery lub cyfry, używając wyłącznie małych liter, cyfr, `-` lub `_`, np. `cs.json`, `uk.json`, `pt-br.json`).
2. Uzupełnij sekcję `_meta` na górze pliku:
   ```json
   "_meta": {
     "code": "cs",
     "name": "Čeština (CS)",
     "locale": "cs-CZ",
     "author": "TwójNick"
   }
   ```
   - `code`: krótki identyfikator zgodny z nazwą pliku (bez `.json`; maksymalnie 16 znaków, format `^[a-z0-9][a-z0-9_-]{0,15}$`).
   - `locale`: tag kultury BCP-47 używany do formatowania dat/czasu i odmiany liczebników (np. `cs-CZ`, `uk-UA`, `pt-BR`).
   *(Sekcja `_meta` jest opcjonalna — nawet bez niej aplikacja wykryje plik po jego nazwie.)*
3. Przetłumacz wyłącznie **wartości po prawej stronie dwukropka**, nie zmieniając nazw kluczy po lewej stronie ani nawiasów ze zmiennymi:
   - Interfejs i powiadomienia: `{version}`, `{error}`, `{name}`, `{action}`, `{count}`, `{0}`
   - Błędy profili i walidacji: `{path}`, `{actual}`, `{expected}`, `{index}`, `{mode}`, `{original}`, `{clamped}`, `{monitor}`

### 3. Zasady pliku JSON i zachowanie awaryjne
- **Zapisz plik jako UTF-8 (bez BOM).**
- **Czysty JSON:** **NIE** dodawaj komentarzy (`//`, `/* */`) ani przecinków po ostatnim elemencie przed `}`.
- **Niepełne tłumaczenia są w 100% bezpieczne:** brakujące klucze automatycznie podstawiają tekst z `en.json`, więc tłumaczenia w trakcie prac nigdy nie zepsują interfejsu.
- **Odporność na błędy składni:** jeśli plik `.json` ma błąd składniowy, program bezpiecznie go pominie bez zawieszenia aplikacji.

### 4. Testowanie na żywo (bez kompilacji!)
1. W aplikacji wejdź w **Ustawienia → Otwórz folder języków**.
2. Wklej lub edytuj plik `.json` i zapisz zmiany.
3. Zamknij i ponownie otwórz okno **Ustawień** — lista języków odświeży się automatycznie. Wybierz swój język, aby od razu zobaczyć efekt w oknie i menu zasobnika.

### 5. Wysyłanie poprawki na GitHub
Chcesz poprawić sformułowania w istniejącym języku (szczególnie w paczkach wspomaganych maszynowo) albo dodać nowy język do oficjalnej dystrybucji? Otwórz Pull Request (wpisując swój nick w `_meta.author`) lub załącz plik `.json` w [GitHub Issues](https://github.com/EmikoTabaka/BorderlessGaming-Modern/issues).
