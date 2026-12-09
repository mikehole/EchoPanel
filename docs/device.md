# Which Echo

EchoPanel runs on one device: the **Echo Show 5, 1st generation** (2019), codename `checkers`.
It has to be unlocked and running LineageOS before EchoPanel can be installed. Amazon's own
software (Fire OS) can't run it.

## Is yours the right one?

| | Echo Show 5, 1st gen | |
|---|---|---|
| Model number | **H23K37** | On the label underneath, and on the box |
| Released | 2019 | |
| Screen | 5.5", 960 × 480 | |
| Ports on the back | Power, micro-USB, 3.5 mm audio | The micro-USB port is what makes the unlock possible |
| Buttons on top | Volume up, volume down, mute (camera/mic) | |
| Chip | MediaTek MT8163 | |

The 2nd generation Echo Show 5 (2021, codename `cronos`) looks almost the same but is a different
device: it has an unlock of its own, in a separate XDA thread, and EchoPanel has never been run on it. The same goes for
the Echo Show 8 (`crown`) and every other Echo Show. They may work one day; they are untested now.

## The Fire OS version matters more than anything else

Amazon closed the hole the unlock uses in **Fire OS 6575.1** (build NS65751/8848). A Show that has
updated to that version or later **cannot be unlocked** this way.

- **If your Show is new or has been in a drawer, do not set it up.** Don't connect it to Wi-Fi and
  don't let it reach the Fire OS home screen. Go straight to fastboot mode as the
  [setup guide](setup.md#2-get-into-fastboot-mode) describes; it never has to boot Fire OS at all.
- **If it has been in use**, check the version before you do anything else: on the Show,
  Settings → Device Options → About Device. Anything below 6575.1 can be unlocked. Then stop it
  updating: unplug it from the network (forget the Wi-Fi) until you are ready.
- The unlock script also checks for itself and refuses a Show whose bootloader (LK) was built in 2026
  or later.

Buying second-hand, ask the seller for the Fire OS version, or for a unit that hasn't been used
since 2025. If it arrives factory reset and you can't tell, don't set it up: go straight to
fastboot. The unlock script reads the bootloader and refuses one that's too new before it writes
anything.

## What EchoPanel depends on

These are facts about this one device that the code assumes. A port to another device would start
here.

- **The userspace is 32-bit ARM** (`armeabi-v7a`), although the kernel is 64-bit. .NET 10 no longer
  builds 32-bit ARM for Android by default, so the panel's project sets
  `<RuntimeIdentifiers>android-arm</RuntimeIdentifiers>`. Without it the install fails with
  `IncompatibleCpuAbiException`.
- **The screen is 960 × 480**, landscape, at a density of about 1.22. Layouts are drawn for that
  size: a grid of 6 × 4 cells on the home page (beside the clock) and 8 × 4 on other pages.
- **Android 11** (LineageOS 18.1), API 30. The app supports API 21 and up, but has only been run on 30.
- **No Google services.** Nothing in EchoPanel needs them.

## Buttons after the unlock

The unlock changes what the buttons do at power-on. Hold the button down while you plug in the power
lead, and keep holding until something appears:

| Hold while powering on | You get |
|---|---|
| Volume up only | TWRP recovery |
| Volume down only | Fastboot (the unlocked one) |
| Mute + volume down, with USB connected to a PC | USB download (rescue) mode. The screen stays black and the Show connects and disconnects from the PC over and over. It exists for rescuing a badly broken Show, following the unlock thread's instructions, and isn't needed otherwise. If you land here by accident, unplug the power. |
| Nothing | LineageOS, then EchoPanel |

The three-button combination you use *before* unlocking no longer gets you anywhere useful once the
Show is unlocked.
