<div align="center">

<img src="docs/media/readme/icon.webp" width="112" alt="">

# Nockle

**A notch, a dock and a new Start for your Windows PC.**

Free and open source.

<br>

<a href="https://www.youtube.com/watch?v=UbZ1RNuY4vw"><img src="docs/media/readme/trailer.webp" width="100%" alt="The trailer: a notch opens at the top of the screen, a dock plays along at the bottom, Start finds anything"></a>

<sub>35 seconds. Click it to watch with sound on YouTube.</sub>

</div>

<br>

<table>
<tr>
<td width="50%" valign="top">
<img src="docs/media/readme/notch.webp" alt="The open notch with music, three AI apps and the weather">
<h3>A notch with a job</h3>
<p>Music, weather, a timer and notes. Drop files on it to keep them at hand.</p>
</td>
<td width="50%" valign="top">
<img src="docs/media/readme/crew.webp" alt="Claude, ChatGPT and Antigravity as small characters with their limits">
<h3>Your AI crew</h3>
<p>See what Claude, ChatGPT and the others are doing, how much you have used, and who needs you.</p>
</td>
</tr>
<tr>
<td width="50%" valign="top">
<img src="docs/media/readme/dock.webp" alt="The dock, with the icon under the mouse grown larger">
<h3>A dock that plays along</h3>
<p>Your apps, downloads, sound and the time. The taskbar steps aside, and comes back when you quit.</p>
</td>
<td width="50%" valign="top">
<img src="docs/media/readme/start.webp" alt="Start searching for pho, with an app, a setting and files below">
<h3>A Start that finds it</h3>
<p>Apps, files, settings, even sums. Make folders, put everything in your own order, and drag an app onto the bin to uninstall it.</p>
</td>
</tr>
<tr>
<td width="50%" valign="top">
<img src="docs/media/readme/switch.webp" alt="Six open windows, large and side by side">
<h3>Alt+Tab, but large</h3>
<p>All your windows, live and big enough to recognise.</p>
</td>
<td width="50%" valign="top">
<img src="docs/media/readme/glass.webp" alt="The dock made of glass, in front of a sunset">
<h3>Your look</h3>
<p>Black, glass, light or Mac style, with your own colour, shape and icons.</p>
</td>
</tr>
<tr>
<td width="50%" valign="top">
<img src="docs/media/readme/bar.webp" alt="The top bar with its switches open: Wi-Fi, Bluetooth, Quiet, Dark, sound and brightness">
<h3>A top bar, if you like</h3>
<p>Switches, your places and screenshots along the top. In three styles, or not at all.</p>
</td>
<td width="50%" valign="top">
<img src="docs/media/readme/parts.webp" alt="The Extensions page: nine parts with a switch each, and a picture of the notch">
<h3>Only what you want</h3>
<p>The setup asks which parts you like, even just Start. What is off does nothing.</p>
</td>
</tr>
</table>

<br>

## Get it

**[Download the setup](../../releases/latest)**, open it, and pick the parts you want. You can remove it in Windows' settings like any other app.

It isn't signed yet, so Windows will probably warn you first. "More info" and then "Run anyway" opens it. If you would rather not, [build it yourself](docs/BUILDING.md) with two commands.

For Windows 11, 64-bit. Windows 10 should work too, but nobody has tried it yet. It is still early, and hardly tried on other PCs. If you try it, [tell me how it went](../../issues), above all with Windows 10 or two screens.

## Private by default

No account, no ads, no tracking. Nockle goes online for two things: the weather in the city you type, and once a day to ask GitHub for a new version. You can switch off both.

## Found a problem, or have an idea?

Write it under [Issues](../../issues). For a problem, say what you did, what happened, and which Windows you have (press the Windows key and type "winver").

<details>
<summary>What the log can tell, and what to leave out</summary>
<br>

`nockle.log` often knows more. It is in Nockle's `Data` folder, or in `%LOCALAPPDATA%\Nockle` if you used the setup.

Issues are public, and the log can contain your Windows user name and the names of apps and files. Copy only the lines that matter, and look them over first.

</details>

## More

- [The guide](docs/GUIDE.md): everything Nockle does, and what to do if a Windows update breaks something
- [Building and changing it](docs/BUILDING.md)

## Licence

Copyright (C) 2026 DeaxTV. Nockle is free software under the [GNU General Public License](LICENSE), version 3 or any later version: use it, change it and share it. If you share a changed version, share its code under the same terms. It comes without any warranty.

Two things are not covered by it: the film and its music, and Microsoft's .NET, which the setup brings along with its own licence.

<sub>Nockle is an independent project. It is not affiliated with, endorsed by or sponsored by Apple, Microsoft, Anthropic, OpenAI or Google. All names and trademarks belong to their owners.</sub>
