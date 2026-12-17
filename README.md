# DirectOutput Framework R3++, Grand Unified Edition

DirectOutput is an add-in for Visual Pinball and other programs that
provides software control over external feedback devices in a virtual
pinball cabinet.  It helps make virtual pinball feel real by firing
LEDs, solenoids, shaker motors, fans, and more, in sync with the game
action.

## Now with 32/64-bit support

Starting with the August 2024 release, DOF officially supports
combined 32- and 64-bit installs, with both versions installed *in the same folder*,
so that they can share a single set of configuration files.

(In the bad old days, it was necessary to install the two versions
in separate folders, requiring duplicates of all of your config files,
and hand-editing some registry entries.  None of that is necessary any
longer; any tutorials you see advising such steps are out of date.)

## Installation

DOF comes with **two** Windows installer programs, one for the 32-bit
version, and one for the 64-bit version.  In most cases, you should
install **both** versions, because each one will only work with
applications of the same type.  This isn't a rule DOF made up; it's
just the way Windows works.  Most people use a mix of 32-bit and
64-bit applications, making it necessary to have both DOF versions
installed.

To install both editions together, run **both** install programs,
one at a time.  The order doesn't matter.  You should install both
in the same folder, because this will allow the two versions to
share configuration files.  Apart from the need to run the two
separate install steps, DOF will act like a single, unified
program once both versions are set up.

It's best to keep the two editions in sync by installing the **same
release version** for both editions.  If you already have a previous
32-bit version installed, and you want to add the 64-bit build, you
should **also** update your existing 32-bit DOF to the same new
release, so that everything is on the same build version.

The reason that it's now possible to install both editions in a single
folder, with shared config files, is that the new installer separates
the program files into 32-bit and 64-bit subfolders off of the main
install directory.  The new folders are called **x86** for the 32-bit
program files and **x64** for the 64-bit program files.  The DOF
programs all now understand that they're installed in these
subfolders, so they know to look for the configuration files in the
shared parent folder, ensuring that both editions use the same config
files.  All of the registry keys and other references are also aware
of the subfolder structure.  There's nothing you have to move around
or fix up by hand - the two editions will just happily coexist.

If, for some reason, you'd actually prefer to keep the configuration
files for the 32-bit and 64-bit versions separated, that's easy,
too: just install each edition in a separate root folder.

### Install folder naming

The recommended install folder name is **C:\DirectOutput**.  This
isn't required, but it's one of those things where you might save
yourself some hassle by sticking with what everyone else uses.

**DO NOT** install DOF **anywhere** within the Windows **C:\Program Files**
tree or any other Windows system folders.  Windows has some special
security rules for system folders, which can make DOF malfunction if
installed there.  It's best to use a plain folder like C:\DirectOutput.

In the distant past, a few people ran into mysterious problems that *seemed*
to be related to using path names that contained spaces, and/or were on
drives other than C:\ (or whichever drive Windows boots from).  Those
problems were never explained, so the notion that they were somehow
related to forbidden path names was in all likelihood pure superstition,
but superstitious ideas can be hard to shake.  So, if DOF is acting weird
or just not working, and you chose a custom install path instead of the
canonical C:\DirectOutput, you might try reinstalling in C:\DirectOutput,
just to rule out the problem-path theory.

### Nullsoft Installer transition

Starting with the December 2026 release, DOF's installer is based
on NSIS (Nullsoft Scriptable Install System), replacing the WiX
install builder we used in the past.  NSIS is a well-regarded
open-source system that produces fast and compact installer
packages, and the DOF developers believe it will more reliable
and easier to maintain than WiX was.  The setup procedure is
still fully automatic and works just like in the past, except
that the installer programs are now packaged as .EXE files
instead of .MSI's.


## About DOF

Feedback devices are things like lights, beacons, solenoids, shaker
motors, and gear motors that augment the "video game" action with
audio, visual, and tactile effects.  These feedback devices are
physically connected to the PC through an "output controller",
typically a USB device.  A variety of output controllers are in common
use, including LedWiz, PacLed, SainSmart USB relay boards, and
open-source systems such as Pinscape.  

DOF acts as a hardware virtualization layer: it provides a common
interface to the different hardware devices so that the pinball
simulator software doesn't have to speak 10 different USB protocols.
DOF also handles all details of effects timing and device state
management, so that the pinball simulator doesn't have to know
anything about the physical devices; it merely sends DOF data on the
abstract game events, and DOF takes care of mapping the game events to
device effects, mapping the device effects to hardware states that
evolve over time, and mapping the hardware states to the output
controller protocol commands necessary to effect same.

DOF documentation can be found at http://directoutput.github.io/DirectOutput/


## History of this edition

DOF was originally created by a fellow who went by SwissLizard.  He
retired from DOF development in 2015, but he kindly made the source
available on github under a permissive open-source license, allowing
DOF to live on and continue to improve, thanks to the work of many
subsequent contributors.  In the years after SwissLizard's departure,
several people created forked version of DOF with their own individual
feature additions.

Around 2018, I merged together all of the active forks that I
could find, creating what I called the MJR Grand Unified edition.
The "R3++" name is a riff on SwissLizard's final release, which he called R3,
with the pluses signifying two major rounds of reunification of
divergent forks that followed.  That's what you're looking at in this repository, assuming that you're
looking at this page on [https://github.com/mjrgh/DirectOutput/](https://github.com/mjrgh/DirectOutput/).

Since creating that first unified edition, I've tried to maintain this
repository as the quasi "official", reference edition of DOF, by
trying to keep it up to date with new work that other developers are
doing on DOF.  I encourage anyone working on adding their own new
features to please contribute their changes back to this version via a
pull request, so that the pin cab community can continue to have a
single reference edition with all of the latest features under one
roof.  The big problem that developed before the first unification was
that new features became mutually exclusive when they only existed on
different forks, so users had to choose *which* new features they
wanted.  We'd all like to avoid lapsing back into that sort of
incoherent mess again.
