# Security

<!-- Full links, because GitHub also shows this page in places where links relative to docs/ break. -->

## Reporting a problem

Please don't open a public issue for a security problem. Report it privately instead: on this repository's
**Security** tab, choose **Report a vulnerability**. Only you and the maintainer can see the report.

Say which version you have, what happens, and how to make it happen. Please leave time for a fix before you
publish the details.

Only the latest release gets fixes.

## What TinyHands can do on your PC

TinyHands hooks the mouse and keyboard, so it's fair to ask what it does with them:

- The hooks exist only while the pointer is on. The mouse hook keeps your clicks from reaching the apps underneath.
- Nothing you type is recorded or stored.
- It never uses the network, and it doesn't need administrator rights.
- It takes commands only from your own Windows account, and only from a fixed list.

The [Safety section of the README](https://github.com/ydango/TinyHandsWindows/blob/main/README.md#safety) has the details. The code is in
[`src/TinyHands/Input`](https://github.com/ydango/TinyHandsWindows/tree/main/src/TinyHands/Input) and [`SingleInstance.cs`](https://github.com/ydango/TinyHandsWindows/blob/main/src/TinyHands/App/SingleInstance.cs).
A way around any of these points is a security problem worth reporting.
