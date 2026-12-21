# Frequent questions and errors

<!-- English version of duvidas-frequentes.md, shown when the program is in English. Same sections and questions, in the
same order: a test checks it. -->

## Before sending anything

**What do I need to do on the PS3 every time I turn it on?**
Enable HEN and wait for the webMAN notice to appear on the screen. Without that notice webMAN is not loaded and the
program cannot talk to the console. This applies every time the PS3 is turned on.

**The PS3 does not show up in the search. What do I do?**
Check, in this order: HEN is enabled and the webMAN notice appeared; the PS3 and the computer are connected to the
same router; the PS3 is not on a guest network. If nothing helps, type the PS3's address by hand (on the console:
Settings > Network Settings > Settings and Connection Status List).

**The PS3 opens the webMAN setup page (`setup.ps3`) by itself and sometimes freezes. Is it the program?**
It is not PS3 Kit: it never asks for that page. What opens it is webMAN's game menu (the "sMAN GUI" option), called
when someone presses START alone or L2 + R2 together in the PS3 menu. A controller lying on the table often presses
L2 and R2 with its own weight. With an empty game list, as on a freshly formatted console, that menu asks to refresh
the list and opens the setup page in the PS3 browser; if this repeats, the console may freeze. To solve it, untick
"sMAN GUI" in the webMAN setup and save, or rest the controller with no weight on the triggers.

## Network

**The PS3 is on Wi-Fi and sending takes too long. Is that normal?**
Yes. The PS3's Wi-Fi is slow, sometimes under 3 MB/s. Prefer connecting the PS3 with a network cable. With a cable, a
10 GB game usually takes 10 to 15 minutes.

**My computer is on Wi-Fi and the PS3 is on a cable. Does it work?**
It does. How the computer connects does not matter, as long as it is on the same router as the PS3. What weighs on the
speed is the PS3's connection.

**The program says the PS3 is on another network.**
The address typed belongs to a different network from the computer's. Check that both are on the same router and that
the PS3's address has not changed.

**The PS3 does not even answer ping, although it is on.**
Guest networks and the router option "client isolation" (or "AP isolation") hide devices from each other. Connect the
computer and the PS3 to the main network and turn isolation off.

**The PS3's address changes from time to time.**
The router may give the console a new address. To solve it for good, fix the PS3's address on the router (DHCP
reservation, usually on the router's "DHCP" or "LAN" screen).

**The PS3 answers but sending by FTP fails.**
Some security program or firewall on the computer, or webMAN itself, is blocking the FTP port. Allow PS3 Kit in the
Windows firewall when it asks. If webMAN has an address limit or ADMIN mode, see the question about security below.

**Can I connect the PS3 straight to the computer, without a router?**
Yes, with an ordinary network cable, if the computer has a free network port. Plug the cable in, wait about a minute and
open the Connect screen: the program notices the cable and shows the address to type on the PS3. Nothing changes in the
Windows settings. While it is like this, the PS3 has no internet.

**I use a VPN or a virtual machine and the program does not find the PS3.**
Windows may be looking the wrong way. On the Connect screen, under "Network card used to talk to the PS3", choose the
card that is on the same router as the console. The option only shows up when more than one card is on.

## Sending and installing

**Can I install from a USB drive connected to the PS3?**
Do not use one. The program sends to the PS3's internal disk, which is much faster and more reliable.

**How much free space do I need?**
Twice the size of the item, plus 2 GB to spare. The file sent and the installed game exist together until the installation ends. When it
ends, the PS3 deletes the file of a large game by itself; the file of a small package is deleted by the program when it
can confirm the installation. The program warns you when there is not enough space.

**How do I send ROMs?**
Drag the folder they are in, named after the system: `SNES`, `NES`, `MEGADRIVE`, `GBA`, `MAME` and the others webMAN
recognises. A single file also works when its extension leaves no doubt (`.sfc`, `.nes`, `.gba`). Everything goes to
`/dev_hdd0/ROMS/`, into the system's folder. To show up on the PS3, it needs the ROMS option ticked on webMAN's setup
page, the ROMS/PKG Launcher (it comes with the webMAN MOD installer) and RetroArch.

**What happens to a game that was skipped?**
A skipped game is one whose installation stood still on the PS3 for a long time: the program goes on to the next one
and, at the end, asks whether to try it again. Lack of space is something else: it shows as a failure, with how much there
is and how much is needed. In that case, delete from the PS3 what you no longer use and send the item again.

**The PS3 did not install by itself (`install.ps3` failed).**
This depends on the webMAN version and may fail. In that case the file is already on the PS3 and you install it by
hand: in the console's menu, go to Game > Package Manager > Install Package Files > Standard and choose the file.

**I ticked unstable network mode and the file went by FTP anyway. Why?**
In that mode it is the PS3 that fetches the file from the computer, and the PS3's downloader only handles packages
(`.pkg`) well. Themes, disc images and folders go by FTP, which resumes from where it stopped if the network drops.

**In unstable network mode the sending stopped and does not come back. What do I do?**
Look at the TV: when a download fails, the PS3 may leave a notice open that holds back the next requests. Close the
notice and try again. If that does not solve it, restart the PS3 and enable HEN once more.

**Does the program touch files that are not its own?**
Not by itself: when sending, it never replaces a file it did not send (the new one gets another name) and only
cleans up what it sent. A theme or cover it had sent before is replaced by the new version. Anything else needs your yes: in the Library you can remove an item the program did not send,
after a stronger warning, and on the Saves screen it asks before restoring a save over another.

**How do I know there is a new version of PS3 Kit?**
When it opens, the program checks its page on GitHub and shows a strip at the top of the window when there is a new
version. It downloads and replaces nothing by itself: the button on the strip opens the Update page of the PS3 Kit
site (in Portuguese for now), with what changed and how to update. To turn the notice off,
use the About window.

## Error codes that appear on the TV

The codes are the PS3's own, not PS3 Kit's. The causes below are the most common; the same code may have another.

**The TV showed error 80029563, 80029564 or 80029567 when installing a package. What is it?**
Almost always the unlock is not active in this session: on a console with HEN, enable HEN again and repeat the
installation. If it goes on, the package arrived incomplete (send it again) or is not meant for your console's type of
unlock.

**The TV showed error 80010006 when installing. What is it?**
The PS3 went to install a package that is no longer in the folder. It happens when an installation request waits behind
a notice open on the TV and the file is deleted in the meantime. Close the notice and send the package again.

**The TV showed error 80023324 in the middle of a download. What is it?**
The download made by the PS3 stopped. It is common with weak Wi-Fi. Close the notice on the TV and send again; if it
repeats, untick unstable network mode, and sending goes by FTP.

**The TV showed error 8071053D or 80710092 in unstable network mode. What is it?**
The PS3 could not reach your computer to fetch the file. Check that the Windows firewall allowed PS3 Kit, that no
antivirus is blocking it and that both devices are on the same network. Without unstable network mode, sending goes by
FTP and does not depend on this.

## Security

**How do I make webMAN safer?**
Turn on webMAN's ADMIN mode, or limit access to your computer's address, in the webMAN setup. That way other devices
on your network cannot touch the console. If you turn this on and the program stops finding the PS3, check that
setting.
