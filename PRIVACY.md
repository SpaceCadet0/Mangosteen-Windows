# Privacy Policy — Mangosteen for Windows

*Last updated: 28 December 2026*

Mangosteen is a file converter and toolbox that runs entirely on your computer. It does not collect, send or
share any personal data.

## What Mangosteen does not do

- It does not send your files anywhere. Conversions, tools, text recognition and background removal run on your
  device; no file, image, text or other content leaves your computer.
- It connects to the internet only when you choose **Check for Updates…**: it then asks GitHub (api.github.com) for
  the number of the latest version. Nothing about you or your files is in that request; like any website, GitHub
  sees your IP address and the app's version. Mangosteen never checks on its own and downloads nothing.
- It has no accounts, no analytics, no advertising, no crash reporting and no tracking of any kind.
- It does not sell or share data with anyone, because it has none to share.

## What stays on your computer

Mangosteen keeps a few files for its own use in your user folder (`%LOCALAPPDATA%\Mangosteen`, or the package's
folder in the Microsoft Store version). They are never sent anywhere, and you can delete them at any time:

- **Settings** (`settings.json`): your language and options.
- **Watermark** (`watermark.json`): the text, the location of the logo and the look of your last watermark.
- **Recent results** (`history.json`): the names and locations of the files Mangosteen created, the operation and
  the time, so the tray menu can show them. "Clear History" in the tray menu empties it.
- **Log** (`mangosteen.log`): a technical record of what the app did, including the paths of files you worked
  with and errors, to help with troubleshooting. It stays on your computer unless you choose to attach it to a
  bug report yourself.
- **Helper files**: FFmpeg and the background-removal model are unpacked here on first use.

Results are saved next to your original files. Mangosteen never changes or deletes the originals; "Delete Result"
moves only a result to the Recycle Bin.

## Mouse, keyboard and clipboard

To open its wheel, Mangosteen watches for Shift, Ctrl or Alt held together with a right-click in File Explorer or
on the desktop. It does not record what you type or your other clicks; for that combination only, the local log notes
where the wheel opened and for which files. The
clipboard is used only when you choose "Copy" or "Path", to put the selected files or paths on it.

## Children

Mangosteen does not collect data from anyone, including children.

## Changes

If this policy changes, the new version will be published at this address with a new date.

## Contact

Questions about privacy: open an issue at https://github.com/SpaceCadet0/Mangosteen-Windows/issues

---

# Политика конфиденциальности — Mangosteen для Windows

*Обновлено: 28 декабря 2026 года*

Mangosteen — конвертер файлов и набор инструментов, который полностью работает на вашем компьютере. Он не собирает,
не отправляет и не передаёт никакие персональные данные.

- Файлы никуда не отправляются. Конвертация, инструменты, распознавание текста и удаление фона выполняются на
  устройстве.
- В интернет приложение обращается, только когда вы выбираете **«Проверить обновления…»**: тогда оно спрашивает у GitHub
  (api.github.com) номер последней версии. В этом запросе нет ничего о вас и ваших файлах; как и любой сайт, GitHub видит
  ваш IP-адрес и версию приложения. Сам Mangosteen ничего не проверяет и ничего не скачивает.
- Нет учётных записей, аналитики, рекламы, отчётов о сбоях и какого-либо отслеживания.
- На компьютере, в папке `%LOCALAPPDATA%\Mangosteen` (или в папке пакета в версии из Microsoft Store), хранятся
  только настройки, последний водяной знак (текст, расположение логотипа и вид), список недавних результатов (имена и
  расположение созданных файлов) и технический журнал с путями к файлам. Они никуда не отправляются, их можно удалить в любой момент; историю очищает пункт «Очистить историю».
- Чтобы открыть колесо, Mangosteen реагирует на Shift, Ctrl или Alt вместе с правым щелчком в Проводнике или на рабочем
  столе. Набираемый текст и остальные щелчки не записываются; только для этого сочетания локальный журнал отмечает,
  где открылось колесо и для каких файлов. Буфер обмена используется только для действий «Копировать» и «Путь».
- Оригиналы файлов никогда не меняются и не удаляются; «Удалить результат» отправляет в корзину только результат.

Вопросы: https://github.com/SpaceCadet0/Mangosteen-Windows/issues
