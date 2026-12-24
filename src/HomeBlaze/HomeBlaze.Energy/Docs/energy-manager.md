---
title: Energy Manager
navTitle: Energy Manager
---

# Energy Manager

**The energy manager controls nothing until you switch it on.** It reads what HomeBlaze has recorded about your house and calculates what you would have saved by charging your car with the sun. Your wallbox, your car and your house battery work exactly as before, whatever you enter in the settings. Only when you [let it control your wallboxes](#let-it-control-your-wallboxes) on its page, it really pauses your cars and changes how fast they charge. It never controls the house battery.

- [What it does](#what-it-does)
- [Quick start](#quick-start): from nothing to the first numbers
- [The page](#the-page): [would it be worth it?](#overview-would-it-be-worth-it), [what would change for my cars?](#charging-what-would-change-for-my-cars), [why did my car wait?](#day-why-did-my-car-wait), [can I trust the numbers?](#check-can-i-trust-the-numbers)
- [Let it control your wallboxes](#let-it-control-your-wallboxes): switching it on, going back, [when something goes wrong](#when-something-goes-wrong)
- [Settings](#settings): prices, house battery, dark days, a minimum level for your car, several energy managers
- [What the messages mean](#what-the-messages-mean)
- [Planned](#planned)
- [File, calculation and limits](#file-calculation-and-limits): the technical part

---

## What it does

On a sunny day, the panels on your roof often deliver more power than the house needs. The rest flows into the grid, and you get little money for it. In the evening you plug in the car and buy power for several times that price.

What if the car got this spare sun instead? The energy manager plays the recorded days again in a simulated house, twice: once with a car that charges at once when you plug it in, and once with a car that waits for the sun, charges as fast as the sun allows and pauses when it is gone. The difference is what you would have saved.

It controls the **wallbox**, the charging station on the wall, only when you [switch that on](#let-it-control-your-wallboxes). It does not wait for cheap hours yet, which is [planned](#planned).

Two units appear all the time. A **kilowatt (kW)** says how fast energy flows, a **kilowatt-hour (kWh)** is an amount of energy. A car that charges with 7 kW for one hour gets 7 kWh.

---

## Quick start

You need about 10 minutes, and these devices in HomeBlaze: a meter that shows what you buy from and sell to the grid, your solar system (usually its inverter), your wallbox and, if you have one, your house battery. HomeBlaze records them by itself, and a few recorded days already give first numbers.

### 1. Create it

Click **Browser** in the menu and then **Create**. Search for "energy manager", choose it and enter a file name, such as `EnergyManager`. The first three sections of the dialog are enough. The button at the bottom leads from one to the next.

![The dialog with the section Your house, in which the grid meter is already chosen](images/energy-manager-dialog.png)

### 2. Your house

What HomeBlaze can find out is already filled in. Choose the rest from the lists, which show what each device says right now.

| Field | What to choose |
|---|---|
| **Grid meter** | The power at the connection of your house to the grid |
| **Solar power** | The power of your panels, usually from the inverter |
| **House battery** | Its power and its charge level. Its size, where it stops and how fast it charges are in its data sheet. Without a battery, leave it out |

**Check the direction of every value.** A meter can count buying as plus or as minus, and with the wrong one every result is wrong. Below each value you read what it means now, such as "Now importing 1.2 kW". If that is not true, switch on **Turn the direction around**. A good moment is a sunny noon: then you sell to the grid, the panels produce, and the battery charges.

**The solar value contains the battery** is about inverters that count both together. If the solar value is clearly above 0 at night, while the battery supplies the house, leave it on. If it is about 0, switch it off.

### 3. Your wallboxes

Click **Add your wallbox** and choose it. A single wallbox is already there. If you have two, the arrows say which car gets the sun first.

### 4. Your prices

Enter what you pay for one kWh, with all fees and taxes that come with it, and what you get for one. If the night is cheaper, click **Add a time with another price, such as the night**. For a dearer winter, see [Prices](#prices).

### 5. Look at the results

Click **Create**. While it is gray, the line above it says what is still needed. **Energy manager** appears in the menu, and its page shows the first numbers within a minute. To change something later, click **Settings** on this page. All recorded days are then calculated again, so you never have to wait for new ones.

---

## The page

The page has four tabs. Each one answers a question.

### Overview: would it be worth it?

![The tab Overview with the saving and what the energy manager would do right now](images/energy-manager-overview.png)

The large number is what you would have saved in the last 30 days, or since the [first day](#all-the-other-sections) that you choose. Next to it stands what it would do to your cars: how much of their energy would come from the sun, and how often one **would leave with less** energy than it really got. **Show them** leads to these charges. The two bars are the electricity for the whole house, without and with the energy manager. A car that gets less energy is no saving, so what is missing in the cars and in the house battery is already taken away. **How is this calculated?** shows every step.

**Wait some weeks before you decide.** In dark winter weeks the saving is close to zero, which says nothing about the summer. In sunny weeks it is high, but only on days when the car is at home while the sun shines. Never take a good week in June times 52. While a car is plugged in, the numbers can still change, because nobody knows yet how much it wants.

**Right now** shows what each car really does, and next to it what the energy manager would do and [why](#why-the-car-charges-or-waits). So a car can be full in your garage while it would still wait for the sun with the energy manager. "Probably full" means that it has charged and then stopped for half an hour, because no wallbox tells HomeBlaze how full a car is. A car that reports its level is only full when this is close to its charge limit. If you have set up a [minimum level](#a-minimum-level-for-your-car), the car and its charge level stand below the name of the wallbox.

### Charging: what would change for my cars?

![The tab Charging with the share of the sun and a line for each charge, really and with the energy manager](images/energy-manager-charging.png)

At the top are the two figures from Overview. **Each charge** has one line: what really happened, what would have happened with the energy manager, and at the end what it would have saved. The colors of the bars say where the energy comes from. Click a line to see its [day](#day-why-did-my-car-wait), and why the car waited.

"Would have left with 5.3 kWh less" means that the car had to go before it had everything, usually because the sun was not enough. **Left with less** shows only these charges. They have no saving but a dash, and so has a car that still waits, because less energy in the car is no saving. If that happens too often, let it [also charge on dark days](#without-enough-sun).

With a [minimum level](#a-minimum-level-for-your-car), a charge also says with which levels the car came and left, as far as they are known, such as "Small car, 20% to about 64%".

**The savings of the charges do not add up to the one on Overview.** A charge only counts the energy that goes into the car, and energy from the house battery with an average price. Overview counts everything that the house buys and sells, also what it has to buy later because the battery is emptier, and the charges without a saving.

### Day: why did my car wait?

![The tab Day with two timelines side by side, what really happened and what would have happened with the energy manager](images/energy-manager-day.png)

The page starts with the last day on which all cars have finished, really and with the energy manager, and says what that day would have saved, or how much less energy the cars would have left with. Choose any other of the last 31 days. The day is part of the address, so you can keep a link to it. On the left is what really happened, on the right what would have happened with the energy manager. A block with a color is a car that charges, and the color says where most of the energy comes from. A block with a dashed edge is a car that waits or is full. Click a block to see its energy, its cost and the [reason](#why-the-car-charges-or-waits), and the charge level of the car when it is known. When the car paused or the reason changed meanwhile, every part is listed there with its time and its own reason. So are short waits just before and after the block, which can be too small to click.

### Check: can I trust the numbers?

![The tab Check, which says that the simulation matches the meters well](images/energy-manager-check.png)

The simulation **without** the energy manager should come out like your real house. So the tab takes how much they differ in the energy that was bought, adds how much they differ in the energy that was sold, and divides this by all energy that you really bought and sold:

| Difference, in whole percent | What the tab says | What it means |
|---|---|---|
| Up to 10 % | "The simulation matches your meters well" | You can trust the numbers |
| 11 to 20 % | "The simulation is roughly right" | Take the saving as a direction, not as an exact amount |
| More than 20 % | "The simulation is far from your meters" | Do not rely on the saving yet |

Days with a car that is still plugged in are left out, so the cost in this tab is not the one in Overview. With less than 1 kWh to compare, it says "Not known yet".

Two warnings count whatever the percentage is, because then your meters contradict each other:

- "The meters do not add up": at times the house would use less than nothing, together more than 10 % of its consumption.
- "The solar power does not add up": at times the panels would deliver less than nothing, together more than 20 % of their energy. This is checked from 7 recorded days on.

With more than 20 % or one of these warnings, the tab Check has a mark, Overview shows its numbers in grey below a warning, and the widget says that the number is not reliable. **Open "Your house" in the settings** leads to the place where most mistakes are. Check in this order:

1. The directions and **The solar value contains the battery** in the section **Your house** of the settings.
2. Whether a meter is missing there, such as a second solar system or a second battery.
3. Whether your car really charges at once today. If it already waits for the night or the sun, for example with a timer, nothing is wrong, but the saving is usually too high.

It stays an estimate in any case: real wallboxes react later than the simulated one, and some cars do not wake up again after a pause.

### The widget

![The widget of the energy manager](images/energy-manager-widget.png)

The widget shows the saving, how often a car would have left with less, and what the cars would do right now on a [page of your own](../../HomeBlaze/Data/Files/Docs/administration/pages.md#widgets). Write this into the page, with the address of your energy manager:

~~~~markdown
:: HomeBlaze.Components.Widget Path="/EnergyManager"
::
~~~~

---

## Let it control your wallboxes

Until now, everything was calculated. Once the numbers convince you, the energy manager can really do it: pause your cars, start them when the sun is there, and change how fast they charge.

### Before you start

1. **The tab Check** says that the simulation matches your meters. With wrong meters, a car charges at the wrong times.
2. **Nothing else steers the wallbox.** Switch off its own solar mode and its schedule, and the timer of the car. The same counts for an [automation](../../HomeBlaze/Data/Files/Docs/administration/automation.md) that pauses or starts the charging. Two that steer the same wallbox work against each other.
3. **The limit at the wallbox** is the highest one that you ever want. The energy manager goes below it, but never above it, unless you set your own **Highest current** in its settings.
4. **It is the right wallbox.** Plug in your car and look whether Overview shows it there. With a mistyped serial number, HomeBlaze could show the wallbox of somebody else.
5. **The grid meter also answers at night.** Some meters are read through the inverter of the solar system, and that one can sleep without sun. After 3 minutes without the meter, your cars charge at once, also from the grid, until it answers again. If yours does not answer at night, choose **Wait until the values are back** for **Without values of the meters** at each wallbox.
6. **A cable that several wallboxes share** is best protected by the wallboxes themselves, see [Shared cables](#shared-cables).

### Switch it on

Click **Let it control your wallboxes** next to the title. A window says what will happen to which wallbox. Only **Let it control** in this window switches it on. No setting does, and nothing happens by accident.

![The window that asks whether the energy manager may control the wallboxes, with what it does and how to go back](images/energy-manager-control-dialog.png)

Next to the title you always see who decides:

| Next to the title | What it means |
|---|---|
| "Simulation, nothing is controlled" | Everything is only calculated |
| "Controls your wallboxes" | It is on |
| "Starts to control" | It is on and begins within a minute, or waits for something that stands below the title |
| "On, but the spare solar power is not known" | A meter is missing. Your cars do what you have chosen for this, usually they charge at once |
| "On, but cannot control" | Something is wrong. The reason and what to do stand below the title |
| "Gives your wallboxes back" | You have switched it off. This takes some minutes |
| "Simulation, but" a wallbox "stays paused" or "is still limited" | It is off, but you have set a wallbox to "Never charge" |
| "Simulation, but with a problem" | It is off, but nobody knows whether every wallbox was given back. The reason stands below the title |
| "Simulation," another energy manager "controls your wallboxes" | This one only calculates, and the other one controls |
| "Not running, nothing is controlled" | HomeBlaze does not run this energy manager |

### What changes on the page

![Overview while the energy manager controls the wallboxes, with what each one does now and how it charges](images/energy-manager-control.png)

**Right now** shows what each wallbox really does now and why, and no simulation anymore. Next to it you choose [how it charges](#how-a-wallbox-charges). The widget shows the same.

**What really happened changes the side.** While the energy manager controls your wallboxes, the real day is the one *with* it, and the day *without* it is calculated: with a car that charges at once and gets as much energy as it really got. So in Charging and Day you always find "without" on the left or above and "with" on the right or below, and each side says whether it is "real" or "simulated". On a day on which you have switched it on or off, a line shows when the sides changed. A single charge counts as real with the energy manager when it controlled the wallbox for more than half of the time.

![A day on which the energy manager was switched on, with a line at this time on both sides](images/energy-manager-control-day.png)

**Your saving goes on.** Overview says "you have saved" when the energy manager has controlled your cars nearly all the time, and otherwise for how many days it did. It contains what a real wallbox does worse than a simulated one. The house battery and the grid of the house with the energy manager are still calculated, otherwise your saving would jump each time you switch the control on or off. One thing it does not show: when your car leaves with less because it had to wait for the sun, nobody knows how much more it would have taken.

You can switch the control on and off as often as you like, also while a car charges.

### How a wallbox charges

| Choice | What the car does |
|---|---|
| **With the sun** | Charges with the spare sun and pauses without it, as you have [set it](#without-enough-sun) |
| **At once, as today** | Charges as without the energy manager, for example before a long drive. When you unplug the car, the next one follows the sun again. You can [switch this off](#all-the-other-sections) |
| **Never charge** | Stays paused, also when you go back to the simulation, until you choose something else |

It counts at once. The energy manager steers each wallbox at most once a minute, and after a pause a car first waits for at least 10 minutes. That is easy on the car.

### Go back

Click **Back to simulation**. There is no question before it. Within some minutes every wallbox has its former limit again and no car is paused anymore. A wallbox that is set to "Never charge" stays paused, and the page says so.

When you stop HomeBlaze, it gives your wallboxes back first, and takes them again after the next start.

### When something goes wrong

The page says at the top what is wrong and what to do, and you can [get a message](#get-messages).

| What happens | What your car does |
|---|---|
| **A meter or the house battery does not answer** | For 3 minutes nothing changes. After that the car charges at once, as without the energy manager, until the values are back. You can choose "Charge slowly" or "Wait until the values are back" instead, see [below](#all-the-other-sections) |
| **The grid meter stands still**, so it always reports the same | The energy manager notices it after 4 to 16 minutes, because the meter does not react to your car. Then the same happens at once. Only a meter that stands still near 0 next to a house battery that works, or that uses more than 120 W itself, is not noticed |
| **The internet is gone** | A wallbox that is reached through a cloud goes on with what it was told last: it charges with the same power or stays paused. If the car needs energy, start it at the wallbox or in its app |
| **The wallbox cannot be reached** | The same. It is given back, or steered again, as soon as it answers. On a [shared cable](#shared-cables) that the energy manager protects, the other car only gets what the first one leaves, and waits when that is too little |
| **HomeBlaze is restarted** | The car charges by itself meanwhile. When HomeBlaze has less than 10 seconds to stop, as in a container, see [Known limits](#known-limits) |
| **HomeBlaze crashes or the power fails** | Nobody can give the wallbox back. A paused car stays paused until HomeBlaze runs again, and for good when the files of the energy manager are lost or replaced by an older copy meanwhile, for example from a backup. Then start it at the wallbox or in its app. An automation of yours that pauses the wallboxes during a power failure counts as somebody else, see the next line |
| **Somebody pauses the car** in the app of the wallbox | It stays paused until it is unplugged. To let it go on, choose "At once, as today" and then "With the sun". A pause that comes within about 7 minutes after the energy manager has started the car, or while HomeBlaze does not run, can be taken for its own and end again. **Never charge** on the page is always safe |
| **Somebody starts a car** in the app that the energy manager has paused | It is paused again. Choose "At once, as today" instead |
| **Somebody changes the limit** in the app of the wallbox | The energy manager keeps to a lower limit, but while it changes the power often, it can overwrite the new one before it sees it. So change **Highest current** in its settings, or choose "At once, as today" or "Never charge" before you use the app. It never goes above the highest limit that you had set |
| **The car does not start again** after a pause | Some cars sleep. The energy manager then does not pause it anymore until it is unplugged. Choose "Charge slowly, from the grid if needed" for such a car |

On the page, a wallbox says what is special:

| In Overview | What it means |
|---|---|
| "The energy manager is about to control it." | Wait a minute |
| "The energy manager gives it back to what you have set. This can take some minutes." | Wait some minutes |
| "It starts slowly as soon as the wallbox has shown its new limit twice. Behind a slow cloud this can take up to 6 minutes." | Wait. Otherwise the car could start with more power than there is |
| "The car takes no power yet, or it is full." | It may charge but does not. Nothing to do |
| "The car did not start again after a pause. It is not paused anymore until it is unplugged. If it needs energy, unplug it and plug it in again." | Check also whether the car waits for a time or a charge limit of its own |
| "Somebody else has paused it. The energy manager leaves it alone until the car is unplugged. To let it go on, choose "At once, as today" and then "With the sun"." | For example in the app of the wallbox |
| "The wallbox says that it is paused. The energy manager starts it within about 6 minutes, unless somebody else has paused it in the meantime." | Wait. Shortly after a start, the energy manager cannot tell yet who has paused it |
| "It is set to "Never charge". Until you choose something else, it keeps what the energy manager has set, also while it is not controlled." | It stays paused and keeps its limit. When somebody starts it in its app meanwhile, it charges with this limit |
| "It is set to "At once, as today", so the energy manager leaves it alone." | It charges as without the energy manager |
| "The spare solar power is not known, so it may charge at once." | A meter is missing, see the top of the page. Instead of "may charge at once" it can be "may charge slowly" or "waits" |
| "The wallbox does not report its power, so it may charge at once." | The same, but the wallbox itself is the reason |
| "Choose it again in the settings, or wait until HomeBlaze has loaded it. If the car there was paused, it stays paused until then." | HomeBlaze does not find the wallbox at its place anymore. Move it back or choose it again |
| "The wallbox is offline or does not report its state." | Check its power and its internet connection |
| "HomeBlaze cannot read the serial number of the wallbox, so the energy manager leaves it alone." | The car may stay paused, so check it in the app of the wallbox. The log of HomeBlaze says what is wrong |
| "It goes on with what it was told last, so the car may stay paused, or charge without enough solar power." | The energy manager cannot reach it. Check its power and its internet connection. It is given back, or steered again, as soon as it answers |
| "The wallbox did not take several commands, so the energy manager leaves it alone for up to an hour. Until then the car may stay paused. Check it in its app." | Often the app says why, for example that it is locked |
| "The energy manager cannot save what it needs to give it back, so it leaves it alone. The car usually charges as without it, also from the grid. Check whether the disk of the computer is full." | It never changes a wallbox that it could not give back |
| "Somebody else has changed its limit to 5.5 kW. The energy manager does not go above it." | If this was not you, check the app |
| "Something is wrong with the commands to it. The energy manager tries again." | **Details** says what. If it stays, check the wallbox |

### Get messages

While the energy manager controls your wallboxes, it can send messages to your phone or your browser. Choose in the section **Notifications** of the settings what about:

- **Problems**, which is on: a meter or a wallbox that does not answer, a car that does not start again, a wallbox that does not take commands, and a full disk.
- **Cars**: a car was plugged in, with its plan, or unplugged, with its energy, or somebody else has paused it.
- **Less power**: a car gets less than it could, because the shared cable is full or somebody has changed the limit of the wallbox.

Everybody who can get messages from HomeBlaze gets them, for example a [phone](../../HomeBlaze/Data/Files/Docs/devices/Pushover.md), unless you switch on **Only for some** and choose. The same problem is not told again within 24 hours, unless it lasts. [Messages](#messages) has the details.

### Renaming, replacing and swapping wallboxes

A wallbox is known by its serial number, so you can rename or move it in HomeBlaze at any time. Choose it again in the settings after that.

- **A new wallbox at the place of the old one** charges by itself for 15 minutes before the energy manager controls it. Until then the page says "Another wallbox has answered at its place. The energy manager controls it from 14:35 on." or "This wallbox is new, and the one with the serial number 123 cannot be found. If its number is mistyped, correct it. The energy manager controls it from 14:35 on." In this time you can correct a mistyped number, before the wallbox of somebody else is controlled. After that it would be, and the page names it once you have corrected the number.
- **A wallbox that was replaced while its car was paused** stays paused, and nobody can change that from HomeBlaze anymore. The page says at the top "The wallbox with the serial number 123 cannot be found. It was left as it was, so it may still be paused. Check it in its app. It is given back when it is there again." Check in its app that it is not paused and that its limit is right. Then click **I have checked it**, and the energy manager forgets what it had changed there.
- **Two entries for the same wallbox** are noticed: only one of them controls it, and the other one says ""Wallbox" is the same wallbox, with the same serial number. Only one of them can control it."
- **Before you remove a wallbox** from HomeBlaze, choose "At once, as today" and wait until it is given back.

**Do not delete an energy manager that has controlled your wallboxes.** Click **Back to simulation** instead. If you still want to delete it, wait until the page no longer says that it gives your wallboxes back. Otherwise a paused car can stay paused for good, because nobody tries again when the cloud of the wallbox does not answer at this moment. An energy manager also knows in which time your cars were held back, and others need this for their results, see [Compare several settings](#compare-several-settings).

---

## Settings

**Settings** on the page opens the dialog from the quick start. Every field says what it does and what applies without it. No setting switches the control on or off. While the energy manager controls your wallboxes, changes count for them at once, otherwise only for the simulation.

### Prices

![The section Your prices with a summer, a winter and the rest of the year, each as one line with its dates and prices](images/energy-manager-prices.png)

The prices only change what things cost. The energy manager does not wait for cheap hours yet.

- **Times with another price**, such as the night or the weekend, belong below the two prices. The colors of the week show which price applies when. **Add the remaining times** fills the hours that have no price of their own yet.
- **Parts of the year**, such as the winter, are added with **Add a part of the year with other prices, such as the winter**. Each part is then one line with its dates and the colors of its prices, so you can compare them. **Edit** opens it. A new one starts with the prices and times of the rest of the year, so you only change what is different. Days that are in no part are the **Rest of the year**. So four seasons are three parts and the rest.
- **Holidays** have the prices of a Sunday. They appear as soon as there is a time with another price.
- **Currency** is three letters, such as `EUR`, `CHF` or `USD`. It only changes how amounts are shown.

### Without enough sun

Normally a car pauses until the sun is back. On dark days it can then leave with less energy. These settings change that:

| You want | Where | Setting |
|---|---|---|
| A car that also charges on dark days | Your wallboxes | **Without enough sun**: "Charge slowly, from the grid if needed". The car always gets at least the minimum of the wallbox, usually 4.1 kW, and more when the sun shines. Also right for a car that does not wake up after a pause |
| A car that always has at least 30 %, and waits for the sun with the rest | Your wallboxes | **Always charge to a minimum level first**, see [below](#a-minimum-level-for-your-car) |
| Fewer pauses when clouds pass | Your wallboxes, More about this wallbox | **Help without enough sun**: so much may come from the house battery or the grid before the car pauses, such as 1 kW |
| The house battery to help the car | Your house, Who gets the sun first, and more | **Battery helps the car from** 70 % and **Battery starts the car from** 90 % |
| A full house battery first | The same place | **Battery comes first up to** 80 %. Without a change it is 40 %: below that the sun fills the house battery, above it the car comes first |
| A wallbox that stays as it is today | Your wallboxes | **How it charges**: "At once, as today" |

A wallbox with three phases gives a car at least 4.1 kW, one with a single phase 1.4 kW. The electrician or the data sheet of the wallbox says how many it has. With less spare sun than that, a car cannot charge from the sun alone.

### A minimum level for your car

*"The car should always have at least 30 %, so that we can drive at any time. The rest may wait for the sun."* For this, HomeBlaze must know how full the car is. So you only find this setting when one of your cars reports its charge level to HomeBlaze.

1. Open **Settings**, **Your wallboxes** and the settings of the wallbox, and switch on **Always charge to a minimum level first**.
2. Choose the **Car**. A single one is already chosen. Below it you see its level.
3. Enter the **Size of its battery**. Some cars estimate it, and then it is already filled in. The estimate is usually a few percent too low. Otherwise look into the papers of the car, and take what you can use and not the larger advertised size.

![The settings of a car with its level, the minimum level and the size of its battery](images/energy-manager-car.png)

Below the minimum level the car charges at once at full power, also at night and from the grid. From there on it waits for the sun as before. It stops a little above the minimum, usually at 31 to 32 % instead of 30 %, because a car that has started charges for at least some minutes.

**What "about" means.** A car measures its level only now and then. From the last measured level and the energy that the wallbox has delivered since, the energy manager calculates the present one, and then says "about 46%, read 2 h ago". The size of the battery matters here: if you enter one that is 10 % too large, every calculated rise is 10 % too small, until the car reports again. One tenth of the energy is assumed to be lost while charging, which fits most wallboxes with three phases. A car that charges slowly loses more, which you can change below **More about this car**.

**When the level is not known**, for example because the car has not reported since its last drive, the car charges with the sun only. With **While its level is not known** you can let it charge at once instead. Overview says why a level is not known:

| In Overview | What to do |
|---|---|
| "The car has not reported it yet." | Check in its app whether it is connected. The energy manager never wakes a car up |
| "The car has not reported it since its last drive." | Wait, or open the app of the car, which often makes it report |
| "More was charged than fits into its battery. Check the size of the battery in the settings." | Enter the right size. If it is right, another car was plugged in |
| "The level of this car does not rise, so another car seems to be plugged in." | Choose the right car or **A guest** |
| "This car says that it is not plugged in, so another car seems to be here." | The same |

**Several cars and guests.** If two cars take turns at one wallbox, click **Add another car**. Overview shows the one that reports that it is plugged in. A car that has said this at another wallbox does not count here. You can always choose another one there, or **A guest**, whose level nobody knows. The choice ends when the car is unplugged. If the same car seems to be at two wallboxes, Overview asks you which one is where.

**What the simulation does not know.** It plays days that are over, so it only knows what the cars have reported and not what you have chosen in Overview. With a single car, it takes every guest for this car, and Overview says so.

**What does it cost?** Create a second energy manager without the minimum level and [compare them](#compare-several-settings). The minimum costs something when the car often comes home nearly empty in the evening. In the tab Charging you see whether a car would still have left below it, because there was not enough time.

### All the other sections

- **Shared cables** are for two or more wallboxes on one cable or fuse. Enter what it can carry and which wallboxes are on it, and they never get more than that together. Other devices on the cable do not count, so this does not protect the connection of your house.
- **Waiting times** keep a car from starting and stopping with every cloud. A car starts after 5 minutes with enough sun and pauses after 5 minutes with too little.
- **Notifications** are the [messages](#get-messages) that you get while the energy manager controls your wallboxes.
- **While the energy manager controls it** is in **More about this wallbox** and has three settings: what the wallbox does without values of the meters ("Charge at once, as today", "Charge slowly" or "Wait until the values are back"), what happens after a pause by somebody else ("Leave it paused for this car", "Leave it paused until I change how it charges" or "Start it again when there is enough sun"), and whether the next car follows the sun again after "At once, as today".
- **General** has the name and the first day that counts.
- **Voltage** is below **Who gets the sun first, and more**. It is 230 V in most countries, 240 V in the US and Canada, and 200 V in Japan. In these three a car charges with one phase, so also choose "1 phase" for the wallbox.

### Compare several settings

Create a second energy manager with another name and change what you want to compare, such as a house battery that comes first. With two or more, the tab Check shows a table with the cost and the saving of each. Give all of them the same first day. Energy managers with different currencies are listed too, but their costs cannot be compared.

This also works while one of them [controls your wallboxes](#let-it-control-your-wallboxes): those that only simulate show next to it what they would have done. Give them all the same wallboxes, because the power of a wallbox that is missing in one counts as consumption of the house there, also without a manager. All of them have the same real cost and the same cost without a manager, and each one has its own saving.

Do not delete an energy manager that has controlled your wallboxes as long as you want to compare its time. Click **Back to simulation** on its page instead, and wait until it has given the wallboxes back, see [Renaming, replacing and swapping wallboxes](#renaming-replacing-and-swapping-wallboxes). Without it, the others do not know anymore that your cars were held back in this time. They would think that your cars charge so slowly by themselves, and their results for this time would be wrong. With the same file in the same place, they are right again. Moving or renaming the file while HomeBlaze is not running has the same effect, because the recorded values stay at the old address, so do it while HomeBlaze is running. A wallbox also keeps its name in `loads` best: with another name, the manager forgets how much it had asked of it, and only assumes that your car was held back.

How a wallbox charges ("With the sun", "At once, as today" or "Never charge") is different from the other settings: it counts from the moment you change it, because it can change several times a day. To see what another choice would have done before, use a second energy manager.

---

## What the messages mean

### Why the car charges or waits

Overview says what applies right now, Day what applied for a longer time. "Spare solar power" is what your house does not need itself.

| In Overview | In Day | What it means |
|---|---|---|
| "No car is plugged in." | "No car was plugged in." | Nothing to do |
| "There is not enough spare solar power." | "There was not enough spare solar power for long enough." | The car waits. It needs at least the minimum of the wallbox, usually 4.1 kW |
| "Would start at 14:35 if the sun stays." | "There was enough spare solar power, but it first had to last for some minutes." | A short gap between clouds is not enough to start |
| "There is enough spare solar power." | "It followed the spare solar power." | The car charges with the sun |
| "There is too little spare solar power at the moment. The car would keep charging for now." | | A cloud that just came. Nothing happens yet |
| "There is too little spare solar power. Would stop at 14:35 unless the sun comes back." | "There was too little spare solar power, but it kept charging for some minutes." | The house battery or the grid helps for some minutes, so that the car does not pause with every cloud |
| "There is too little spare solar power, but after its start it would first charge for some minutes. Could stop at 14:35." | "There was too little spare solar power, but it had just started and first charged for some minutes." | A car that has started charges for at least 10 minutes |
| "After its stop it would first pause for some minutes. Could start at 14:35." | "It had just stopped and first paused for some minutes." | A car that has paused waits for at least 10 minutes |
| "There is too little spare solar power, but the house battery would be full enough to help." | "There was too little spare solar power, but the house battery was full enough to help." | You allow this with the two settings **Battery helps the car from** and **Battery starts the car from** |
| "The spare solar power is not enough alone, the house battery or the grid would add the rest that you allow." | "The spare solar power was not enough alone, the house battery or the grid added the rest that you allow." | You allow this with **Help without enough sun**. Without a house battery, the sentence only names the grid |
| "There is too little spare solar power, but this wallbox is set to keep charging slowly." | "There was too little spare solar power, but this wallbox is set to keep charging slowly." | You have chosen "Charge slowly, from the grid if needed" |
| "The shared cable would have no room for more." | "The shared cable had no room for more." | Another car uses the [shared cable](#all-the-other-sections) |
| "The car would take less than it could get, for example because it is nearly full." | "The car took less than it could get, for example because it was nearly full." | The car decides this itself |
| "The car is below the level that it should always have." | "The car was below the level that it should always have." | It charges at once, also at night and from the grid. You have chosen a [minimum level](#a-minimum-level-for-your-car) |
| "The level of the car is not known, and you have chosen that it charges at once then." | "The level of the car was not known, and you have chosen that it charges at once then." | The same, until the car reports its level |
| "With the energy manager, the car would already have all the energy that it probably needs." | "It already had all the energy that it probably needs." | The car is full. As long as it is plugged in, its need is an assumption: the average of the chargings before |
| | "It already had as much energy as it really got." | The car has left, so its need is known |
| | "It really took almost none." | The car was full when it was plugged in |
| "This wallbox is set to charge at once, with or without the energy manager." | The same | You have chosen "At once, as today" |
| "This wallbox is set to full power, also from the grid." | The same | The same as at once. Only a file can set this |
| "Charging is switched off in the settings." | The same | You have chosen "Never charge" |

"Most of the time:" stands in front when there were several reasons, and "The longest of several reasons:" when none of them applied for half of the time.

While the energy manager controls a wallbox, Overview says what it really does, and some of these sentences are then shorter:

| In Overview, while it controls | What it means |
|---|---|
| "It starts at 14:35 if the sun stays." | A short gap between clouds is not enough to start |
| "There is too little spare solar power. It pauses at 14:35 unless the sun comes back." | The house battery or the grid helps for some minutes |
| "There is too little spare solar power, but it has just started and first charges for some minutes. It can pause from 14:35 on." | A car that has started charges for at least 10 minutes |
| "It has just paused and first waits for some minutes. It can start from 14:35 on." | A car that has paused waits for at least 10 minutes |
| "There is too little spare solar power, but the house battery is full enough to help." | You allow this in the settings |
| "The spare solar power is not enough alone, the house battery or the grid adds the rest that you allow." | You allow this in the settings |
| "The shared cable has no room for more." | Another car uses it |
| "The car takes less than it could get, for example because it is nearly full." | The car decides this itself |
| "It is set to "Never charge"." | You have chosen it |
| "It is set to "At once, as today"." | You have chosen it |

The results are some minutes old. When an announced time is already over, Overview says so: "It was to start at 14:35 if the sun stayed.", "There was too little spare solar power. It was to stop at 14:35 unless the sun came back.", "There was too little spare solar power, but it had just started and first charged for some minutes. It was allowed to stop at 14:35." or "It had just stopped and first paused for some minutes. It was allowed to start at 14:35."

For what really happened without the energy manager, HomeBlaze only knows the power of the wallbox and whether a car was plugged in:

| On the real side of Day | What it means |
|---|---|
| "It could have charged, but the car took no power." | The energy manager let it charge, but the car or the wallbox did not. This can also be a pause by somebody else |
| "The car was plugged in but did not charge. The recording does not say why." | Perhaps a timer, or the car was not ready |
| "The car had stopped charging, so it was probably full." | It took no more power until it left |
| "The car took no power, so it was probably full." | It was plugged in and never charged |
| "The wallbox reported no car at this time." | The wallbox delivered power, but said that no car was plugged in |

### At the top of the page

Names in quotation marks are those of the fields in the settings, and a link opens the right section. **Details** shows what the energy manager reports, with the addresses from its file.

| Message | What to do |
|---|---|
| "This energy manager is not set up yet." | Click **Set it up** |
| "Calculating the recorded days" | Wait a moment. The numbers on the screen are still the old ones |
| "Waiting for recorded values." | Wait some minutes. HomeBlaze has just started, or nothing is recorded yet |
| Waiting for "Grid meter". HomeBlaze may still be loading it. | Wait up to 5 minutes |
| "Grid meter" was not found. It may have been renamed or removed. Choose it again in the settings. | Choose the device again. Move a device only while HomeBlaze is running, otherwise its recorded days stay at the old address |
| "What you pay" is still needed in the settings. | Enter it |
| Please correct "House battery: size". | The sentence behind it says what is possible |
| "The file of this energy manager has settings that cannot be used." | Open the settings, which list them, or correct the [file](#the-file) |
| "The consumption without the cars is unknown for" a share "of the simulated time, because a car changed its power right after values were missing." | The results are less reliable for this share. Check whether your devices are often offline for a short time |
| "No results yet. The simulation starts on" and a date | Choose an earlier first day in the section General, or wait for this one |
| "Recorded values are missing, so the results are less reliable. Check whether your devices were offline." | **Details** has the list |
| "No results, because not all values were ever recorded at the same time. Check whether your devices were offline." | A value in the list of **Details** is the wrong one, or its device is new. Then wait until it has values |
| "NotificationTargets: nobody at" and an address | Nobody there can get messages. Correct the address in `notificationTargets` in the file |
| "The results could not be calculated. HomeBlaze tries it again every minute." | If it stays, **Details** says why, for example that the disk is full |
| "The results are 2 h old" | Nothing newer was recorded. Check whether the meters and the history work |

While the energy manager controls your wallboxes, or gives them back, there can also be these:

| Message | What to do |
|---|---|
| "The energy manager does not know how much solar power is left over. Grid meter 1 is offline. Until this is solved, your cars charge at once, also from the grid." | Check this device, for example whether it is online. What your cars do meanwhile is what you have [chosen](#all-the-other-sections) |
| "The energy manager cannot control your wallboxes, because a setting is wrong. Until you have corrected it, your cars usually charge as without it, also from the grid." | Open the settings. **Details** says which one |
| "The energy manager cannot read or save what it needs to give your wallboxes back, so it controls nothing and your cars usually charge as without it, also from the grid. Check whether the disk of the computer is full, and whether HomeBlaze may write to its data folder." | Make room on the disk, or give HomeBlaze the right to write into its [data folder](../../HomeBlaze/Data/Files/Docs/administration/configuration.md#data-folder) |
| "Something went wrong. Your wallboxes go on with what they were told last, and are given back when this lasts for some minutes." | Wait some minutes. If it stays, **Details** says what to report |
| "Something went wrong, so the energy manager gives your wallboxes back. It tries again by itself." | The same |
| ""Garage" already controls a wallbox or a meter of this energy manager, and only one of them can. Switch one of them back to simulation." | Choose which of the two energy managers controls |
| ""Garage" still gives a wallbox back. This energy manager controls it after that." | Wait some minutes |
| "Waiting for Garage. HomeBlaze may still be loading it." | Wait a minute. If it stays, choose the wallbox again in the settings |
| "The energy manager still gives back a wallbox that is gone from HomeBlaze or from the settings. This can take some minutes." | Wait some minutes |
| "The wallbox with the serial number 123 cannot be found. It was left as it was, so it may still be paused. Check it in its app. It is given back when it is there again." | Bring it back, or check it in its app and click **I have checked it** |
| ""Garage" carries 13.8 kW, but the wallboxes on it can draw 22.1 kW. Nothing limits them while the energy manager is off." | Set lower limits at the wallboxes, so that the cable can carry them together, see [Shared cables](#shared-cables). Instead of "is off" it can be "cannot control all of it" or "controls nothing" |

---

## Planned

None of this exists yet. The first one comes next.

- **Other devices**, such as a socket, a heating element or a heat pump.
- **Appliances with a program**, such as a washing machine that starts when the sun shines, and in any case in time.
- **Cheap hours.** A car may charge from the grid while the price is below a limit, also in a house without solar panels.
- **Prices that change every hour**, loaded automatically.
- **Goals with a time**, such as 20 kWh until 07:00, or three hours a day for a pump.
- **Planning ahead** with a forecast of the sun, of the house and of the prices.
- **Finding out which car is plugged in** also when the cars do not report it.
- **Switching between one and three phases**, so that a car can start with less sun.
- **Limits from the grid operator**, which can ask houses to use less for a while.
- **Steering the house battery**, such as keeping room for the sun at noon, or selling less when the price is below zero.
- **Sharing the sun between several homes** in one building.

---

## File, calculation and limits

This is the technical part. You do not need it to use the energy manager.

### The file

The dialog saves everything in a JSON file in the folder `Files` of the [data folder](../../HomeBlaze/Data/Files/Docs/administration/configuration.md#data-folder). You can also write it by hand: HomeBlaze finds a new or changed file within a few seconds. A file that is no valid JSON changes nothing, so the old settings go on.

Every value has an address, such as `/Devices/GridMeter/Power`. It is the **ID** of the device, which the Browser shows below **Details**, and the name of the value. This file has one wallbox and a house battery:

```json
{
  "$type": "HomeBlaze.Energy.EnergyManager",
  "title": "Energy manager",
  "site": {
    "gridMeters": [
      { "path": "/Devices/GridMeter/Power", "isInverted": false }
    ],
    "productionMeters": [
      { "path": "/Devices/Inverter/Power", "isInverted": false }
    ],
    "productionIncludesBattery": true,
    "batteries": [
      {
        "levelPath": "/Devices/Battery/BatteryLevel",
        "powerPath": "/Devices/Battery/Power",
        "isInverted": false,
        "capacity": 10,
        "reserveLevel": 0.1,
        "maximumChargePower": 5000,
        "maximumDischargePower": 5000
      }
    ]
  },
  "loads": {
    "Wallbox": {
      "$type": "HomeBlaze.Energy.Loads.ChargerLoad",
      "chargerPath": "/Devices/Wallbox"
    }
  },
  "tariff": {
    "currency": "EUR",
    "importPrice": 0.30,
    "exportPrice": 0.08
  }
}
```

Write power in watts (5 kW is `5000`), a share as a number from 0 to 1 (40 % is `0.4`), a duration with hours, minutes and seconds (5 minutes are `"00:05:00"`), and always a point for decimals (`0.30`). Without a house battery, write `"batteries": []`. A setting that is not in the file has its default. A value that is not allowed, such as a level above 1, and a misspelled name inside one of the groups show as an error on the page. A value of the wrong type and a misspelled name at the top level do not: such a value is only in the log, and its whole group keeps its default or its old value.

The changes that most people make, each as a line inside the curly brackets of the entry in the second column. `Wallbox` is the entry of the wallbox in `loads`.

| You want | Where | Line |
|---|---|---|
| To choose the first day | Next to `site` | `"simulationStart": "2026-06-01"` |
| To fill the house battery first | `site` | `"priorityLevel": 0.8` |
| To let the house battery help the car | `site` | `"bufferLevel": 0.7, "bufferStartLevel": 0.9` |
| To charge on dark days too | `Wallbox` | `"whenNoSurplus": "Minimum"` |
| Fewer pauses when clouds pass | `Wallbox` | `"allowance": 1000` |
| A car that always has at least 30 % | `Wallbox` | `"vehicles": { "Car": { "vehiclePath": "/Devices/Car", "capacity": 60, "minimumLevel": 0.3 } }` |
| A car that starts less often | Next to `site` | `"timing": { "startDelay": "00:10:00" }` |
| The other wallbox to come first | `Wallbox` | `"priority": 2` |
| To charge at once, as today | `Wallbox` | `"mode": "Normal"` |

### All settings in the file

#### General

| In the file | What it is | Default |
|---|---|---|
| `title` | The name that HomeBlaze shows | none |
| `mode` | `"Simulation"` only calculates. `"Active"` also controls the wallboxes while `isEnabled` is `true`. **Let it control your wallboxes** on the page sets both | `"Simulation"` |
| `isEnabled` | The main switch of the control. When it is off, every wallbox gets back what you have set at it. **Back to simulation** on the page only changes this one, so that a wallbox that never charges stays off and the warning about a cable without protection is still shown | `false` |
| `notifyAbout` | What you get [messages](#messages) about while the manager controls the wallboxes | `"Problems"` |
| `notificationTargets` | The addresses of those who get the messages, such as `[ "/Services/Phone" ]` | Everybody who can get messages from HomeBlaze |
| `simulationStart` | The first day that counts. If nothing was recorded then, the results start with the first recorded day | The day 30 days ago |
| `site` | [Your house](#your-house) | required |
| `loads` | [Your wallboxes](#your-wallboxes). You choose the name of each entry, without the characters `/`, `[`, `]` and `%` | required |
| `tariff` | [Your prices](#your-prices) | required |
| `timing` | [Waiting times](#waiting-times) | see there |
| `circuits` | [Shared cables](#shared-cables) | none |

#### Your house

These settings are in `site`.

| In the file | What it is | Default |
|---|---|---|
| `gridMeters` | The meters at the connection to the grid. Several are added up | required |
| `productionMeters` | The power of your solar systems. Several are added up | none |
| `productionIncludesBattery` | Whether the solar value also contains the house battery, see the [quick start](#quick-start) | `true` |
| `batteries` | Your house batteries. Several count as one large battery | none |
| `priorityLevel` | Up to this level, the house battery comes before the car. Above it, the car comes first | `0.4` |
| `bufferLevel` | Above this level, the house battery keeps a car charging that has already started. It must be above the `reserveLevel` | `1`, which is off |
| `bufferStartLevel` | Above this level, a car may even start from the house battery. Set `bufferLevel` a bit lower, so that the car does not stop right away | `1`, which is off |
| `residualPower` | So much of the surplus is always left over, in watts | `100` |
| `voltage` | The voltage of one phase, from 100 to 250 volts. It is 230 in most countries, 240 in the US and Canada, and 200 in Japan. In these three countries a car charges with one phase, so also check `phases` of the wallbox | `230` |

Each entry in `gridMeters` and `productionMeters` has:

| In the file | What it is | Default |
|---|---|---|
| `path` | The address of the power in watts | required |
| `isInverted` | Whether the value has the opposite direction | `false` |

Each entry in `batteries` has:

| In the file | What it is | Default |
|---|---|---|
| `levelPath` | The address of the charge level. It must be recorded from 0 to 1, which HomeBlaze shows in percent | required |
| `powerPath` | The address of the power in watts | required |
| `isInverted` | Whether the power is above 0 while the battery charges | `false` |
| `capacity` | The size of the full battery in kWh, as much as you can use | required |
| `reserveLevel` | The battery supplies the house down to this level | `0` |
| `maximumChargePower` | The most it can charge with, in watts | required |
| `maximumDischargePower` | The most it can supply, in watts | required |
| `roundTripEfficiency` | How much of the energy that goes in comes out again | `0.9`, which is 90 % |

#### Your wallboxes

Each wallbox is an entry in `loads` and needs the line with `$type` from the quick start.

| In the file | What it is | Default |
|---|---|---|
| `chargerPath` | The address of the wallbox | required |
| `mode` | `"Optimize"` follows the sun. `"Normal"` charges at once, as without the manager, unless you have paused the car in the app of the wallbox. `"Off"` never charges, also not after the control was switched off. `"Fast"` is the same as Normal for a wallbox | `"Optimize"` |
| `priority` | The lowest number gets the sun first. Wallboxes with the same number share it evenly | `1` |
| `whenNoSurplus` | What the car does without enough sun. `"Off"` pauses it. `"Minimum"` charges slowly from the grid | `"Off"` |
| `allowance` | A car that is charging may take so much from the house battery or the grid before it pauses, in watts | `0` |
| `phases` | How many of the three phases of your connection the car uses, 1 or 3. Only needed when the wallbox does not report it | `3` |
| `maximumCurrent` | The highest current in each phase, in amperes, from 6, or from the lowest current that the wallbox reports. With three phases, 16 amperes are 11 kW | What the wallbox reports, otherwise 16 |
| `reportingDelay` | How long it takes at most until HomeBlaze sees a change at the wallbox, up to 1 hour | `"00:03:00"` |
| `circuit` | The name of the [shared cable](#shared-cables) | none |
| `timing` | Other [waiting times](#waiting-times) for this wallbox only | none |
| `whenDataMissing` | What the car does while a meter does not answer for some minutes. `"Normal"` charges at once. `"Minimum"` charges slowly. `"Off"` pauses it. Only when the manager controls | `"Normal"` |
| `externalChange` | What happens after you have paused the car in the app of the wallbox. `"RespectUntilNotReady"` leaves it alone until it is unplugged. `"RespectUntilModeChanged"` leaves it alone until you change `mode`. `"Override"` charges it again with the next sun | `"RespectUntilNotReady"` |
| `returnToOptimizeOnUnplug` | Whether `mode` goes from `"Normal"` back to `"Optimize"` when the car is unplugged, so that charging at once only counts for one car | `true` |
| `vehicles` | The cars that charge here, if the manager should use their [charge level](#a-minimum-level-for-your-car). You choose the name of each entry, without the characters `/`, `[`, `]` and `%` | none |
| `whenUnknown` | What a car does while its charge level is not known. `"SurplusOnly"` follows the sun. `"Fast"` charges at once | `"SurplusOnly"` |
| `vehicleSelection` | The car or guest that you have chosen in Overview. HomeBlaze writes it itself | none |

Each entry in `vehicles` has:

| In the file | What it is | Default |
|---|---|---|
| `vehiclePath` | The address of the car, or of the part of it that shows the charge level | required |
| `capacity` | The size of the full battery of the car in kWh, as much as you can use | required |
| `minimumLevel` | Below this level, the car charges at once at full power, also at night | `0.3` |
| `efficiency` | How much of the energy from the wallbox reaches the battery of the car | `0.9`, which is 90 % |

#### Waiting times

They keep the car from starting and stopping with every cloud. They are in `timing`, which stands next to `site` and applies to all wallboxes. None can be longer than 24 hours.

| In the file | What it is | Default |
|---|---|---|
| `startDelay` | There must be enough sun for so long before the car starts | `"00:05:00"` |
| `stopDelay` | There must be too little sun for so long before the car pauses. Meanwhile the house battery or the grid helps | `"00:05:00"` |
| `minimumOnTime` | A car that has started charges at least for so long | `"00:10:00"` |
| `minimumOffTime` | A car that has paused waits at least for so long | `"00:10:00"` |
| `changeInterval` | The charging power stays the same at least for so long | `"00:01:00"` |

#### Shared cables

Two wallboxes on one cable or fuse must not take more than it can carry. Each entry in `circuits` is such a cable. You choose its name, without the characters `/`, `[`, `]` and `%`, and write it into `circuit` of each wallbox. Other devices on the same cable, such as a stove, do not count.

**Better let the wallboxes keep the limit themselves.** An electrician can set them up for that, and it works without HomeBlaze. Then write `"isEnforcedByDevices": true`. Otherwise only the manager protects the cable, and only while it controls the wallboxes. When it is switched off, stops or cannot reach them, they get back the limits that you have set at them. If these add up to more than the cable can carry, the manager shows a warning with both numbers while its `mode` is `"Active"`. The safest settings are then limits at the wallboxes that the cable can carry together.

**When one of the wallboxes cannot be reached**, its car may still charge. So the manager keeps the most free for it that it could draw last, also after a restart, and gives the other car the rest. When less than the lowest current of its wallbox is left, usually 6 A, the other car waits, and the page says "The shared cable has no room for more." If you know that the first car does not charge, remove its wallbox from the settings until it answers again. "Never charge" is not enough, because it cannot be told either. Wallboxes that keep the limit themselves need none of this: there no car waits.

| In the file | What it is | Default |
|---|---|---|
| `maximumCurrent` | The most the cable can carry in amperes, the number on its fuse | no limit |
| `maximumPower` | The most the cable can carry, in watts | no limit |
| `isEnforcedByDevices` | Whether the wallboxes keep the limit themselves, because an electrician has set them up for that | `false` |
| `parent` | The name of the larger cable that this one branches off from | none |

#### Messages

While the manager controls your wallboxes, it can tell you what happens. For this, HomeBlaze needs someone who can get messages, such as a [Pushover target](../../HomeBlaze/Data/Files/Docs/devices/Pushover.md). `notifyAbout` holds one or several topics, such as `"Problems, Sessions"`, or `"None"`:

| Topic | You get a message when |
|---|---|
| `Problems` | A meter or the house battery has not answered for more than 10 minutes, a wallbox with a car has not been reachable for 30 minutes, the settings are wrong, a car does not charge again after a pause, the wallbox refuses the commands, or its settings cannot be saved because the disk is full |
| `Throttling` | A car gets less than it could, because the shared cable is full or somebody has changed the limit of the wallbox |
| `Sessions` | A car was plugged in or unplugged, with the energy that it got, or somebody has paused the wallbox in its app |

Each message says what happened, what the manager does now and what you can do. What is over within the usual time is not told. When a problem that you know about has been solved for 10 minutes, you get one more message. When the same thing happens again within 24 hours, you get no new message, unless it is a problem that lasts for 3 hours. The next message says how often it has happened. Only the cars that come and go are told each time. If nobody can be reached, for example because the internet is gone, the manager tries again later, but only as long as the problem lasts. So after an outage of the internet you get no message about it: when it is back, it is over.

#### Your prices

These settings are in `tariff`. The prices are for one kWh. They only change what things cost: the manager does not wait for cheap hours yet.

| In the file | What it is | Default |
|---|---|---|
| `currency` | The three letters of the currency of all prices, such as `"EUR"`, `"CHF"` or `"USD"`. It only changes how amounts are shown | The one of the language of the computer |
| `importPrice` | What you pay at every time without another price | required |
| `exportPrice` | What you get at every time without another price. It can be below 0 | required |
| `windows` | Times of the day with another price, such as the night. They must not overlap. They apply on all days that are in no period | none |
| `periods` | Parts of the year with their own prices, such as the winter. They must not overlap. What they leave is the rest of the year, with the prices and windows above | none |
| `holidays` | Days that count as a Sunday, such as `[ "2026-12-25" ]` | none |

So a price list with four seasons needs three periods, and the fourth season is the rest of the year.

Each entry in `periods` has:

| In the file | What it is | Default |
|---|---|---|
| `name` | Any name you like | none |
| `fromMonth` | The month of the first day | `1` |
| `fromDay` | The first day | `1` |
| `toMonth` | The month of the last day. It may lie in the next year, such as from October to March | `12` |
| `toDay` | The last day. Write `29` for the end of February. With `28`, the 29 February of a leap year has the prices of the rest of the year | `31` |
| `importPrice` | What you pay at every time that none of its windows covers | The `importPrice` of the tariff |
| `exportPrice` | What you get at every time that none of its windows covers | The `exportPrice` of the tariff |
| `windows` | Times of the day with another price. They must not overlap. The windows of the tariff do not apply in a period | none |

Each entry in `windows`, of the tariff or of a period, has:

| In the file | What it is | Default |
|---|---|---|
| `days` | The days on which it applies, one of the three or several | `"Weekday, Saturday, SundayAndHoliday"` |
| `from` | When it begins | `"00:00"` |
| `to` | When it ends. `"22:00"` to `"06:00"` is the evening and the early morning of each day | `"00:00"`, which is midnight |
| `importPrice` | What you pay | required |
| `exportPrice` | What you get | The `exportPrice` next to the windows |

### Two complete files

Change the addresses, the battery and the prices.

#### Two wallboxes, one comes first

```json
{
  "$type": "HomeBlaze.Energy.EnergyManager",
  "title": "Energy manager",
  "site": {
    "gridMeters": [ { "path": "/Devices/GridMeter/Power", "isInverted": false } ],
    "productionMeters": [ { "path": "/Devices/Inverter/Power", "isInverted": false } ],
    "productionIncludesBattery": true,
    "batteries": [
      {
        "levelPath": "/Devices/Battery/BatteryLevel",
        "powerPath": "/Devices/Battery/Power",
        "isInverted": false,
        "capacity": 10,
        "reserveLevel": 0.1,
        "maximumChargePower": 5000,
        "maximumDischargePower": 5000
      }
    ]
  },
  "circuits": {
    "Garage": { "maximumCurrent": 20, "isEnforcedByDevices": true }
  },
  "loads": {
    "Wallbox": {
      "$type": "HomeBlaze.Energy.Loads.ChargerLoad",
      "chargerPath": "/Devices/Wallbox",
      "circuit": "Garage",
      "priority": 1
    },
    "SecondWallbox": {
      "$type": "HomeBlaze.Energy.Loads.ChargerLoad",
      "chargerPath": "/Devices/SecondWallbox",
      "circuit": "Garage",
      "priority": 2
    }
  },
  "tariff": { "currency": "EUR", "importPrice": 0.30, "exportPrice": 0.08 }
}
```

The car at the first wallbox starts first, pauses last and gets everything that is more than the minimum. The second one starts when the sun is enough for the minimum of both, which is about 8.3 kW. Here both hang on one cable that carries 20 amperes. If yours have a cable each, delete the part `circuits` and the two lines with `circuit`.

#### Night prices and a dearer winter

```json
{
  "$type": "HomeBlaze.Energy.EnergyManager",
  "title": "Energy manager",
  "site": {
    "gridMeters": [ { "path": "/Devices/GridMeter/Power", "isInverted": false } ],
    "productionMeters": [ { "path": "/Devices/Inverter/Power", "isInverted": false } ],
    "productionIncludesBattery": true,
    "batteries": [
      {
        "levelPath": "/Devices/Battery/BatteryLevel",
        "powerPath": "/Devices/Battery/Power",
        "isInverted": false,
        "capacity": 10,
        "reserveLevel": 0.1,
        "maximumChargePower": 5000,
        "maximumDischargePower": 5000
      }
    ]
  },
  "loads": {
    "Wallbox": {
      "$type": "HomeBlaze.Energy.Loads.ChargerLoad",
      "chargerPath": "/Devices/Wallbox"
    }
  },
  "tariff": {
    "currency": "EUR",
    "importPrice": 0.28,
    "exportPrice": 0.08,
    "windows": [
      { "from": "22:00", "to": "06:00", "importPrice": 0.20 }
    ],
    "periods": [
      {
        "name": "Winter", "fromMonth": 10, "fromDay": 1, "toMonth": 3, "toDay": 31,
        "importPrice": 0.34,
        "windows": [
          { "from": "22:00", "to": "06:00", "importPrice": 0.24 }
        ]
      }
    ]
  }
}
```

From 1 October to 31 March, a kWh costs 0.34, and 0.24 in the night. In the rest of the year it costs 0.28, and 0.20 in the night. What you get is 0.08 all year, because the winter has no `exportPrice` of its own.

For more parts of the year, copy the block of the winter, put a comma between the two, and change the dates and prices. For another price on Sundays, add a window with `days`, see [Your prices](#your-prices).

### Design

This part describes the code in `HomeBlaze.Energy`, its page, widget and dialog in `HomeBlaze.Energy.Blazor`, and the load contract in `HomeBlaze.Abstractions`. Powers are in W, energies in Wh, levels and shares from 0 to 1. Grid power is positive when importing, battery power is positive when discharging.

#### Overview

```mermaid
flowchart TD
    Configuration["Configuration of EnergyManager"] --> Builder["SimulationSetupBuilder: checks, paths, tariff"]
    Builder --> Runner["SimulationRunner: reads and simulates until now"]
    History["History stores"] --> Reader["TimelineReader: steps of 30 s, sessions, base load"]
    Runner --> Reader
    Reader --> Engine["SimulationEngine"]
    Engine --> Real["Recorded house"]
    Engine --> Without["Virtual house, every car charges at once"]
    Engine --> With["Virtual house with manager, its cars follow the recording while the manager was active"]
    With --> Surplus["SurplusCalculator"]
    Surplus --> Allocator["Allocator"]
    Allocator --> With
    Real --> Results["ResultsCalculator"]
    Without --> Results
    With --> Results
    Results --> Publisher["ResultsPublisher: state of EnergyManager"]
```

| Folder | Holds |
|---|---|
| `Configuration`, `Site`, `Loads` | The configurable subjects below `EnergyManager` |
| `Loads/Vehicles` | `VehicleTracker`, which finds out per wallbox which car is plugged in and what level it really has, for the page and the control. `Levels` has `VehicleLevelEstimator`, a pure function from the readings of a car and the energy of its charger to its charge level |
| `Site/Reading` | `SiteReader` and `LoadPowerReader`, the values of the devices now. The control uses them, the simulation reads from the history |
| `Surplus` | `SurplusCalculator`, a pure function from the readings of grid and battery to the surplus |
| `Allocation` | `Allocator`, a pure function from the surplus, the loads with their states, and the circuits to one setpoint, reason and new state per load |
| `Tariffs` | `Tariff`, the import and export price at a point in time, from periods of the year with their windows and the rest of the year |
| `Simulation/Setup` | Configuration to simulation setup, with all checks |
| `Simulation/Recording` | History to `HouseTimeline`: one value per step and quantity, and the charging sessions |
| `Simulation/House` | The models of the battery, the cars and the energy balance |
| `Simulation/Execution` | One run over a timeline, with the three variants of the house |
| `Control` | `ControlWorker` and `ControlLoop`, which steer the devices, with what is saved about them. The simulation cannot reach them |
| `Control/Notifications` | `ManagerNotifications`, the messages to the owner |
| `Simulation/Recording/RealManager`, `Simulation/Execution/RealManager`, `Results/RealManager` | What the real manager did, read from the history |
| `Results` | Sums per day and session, the comparison and its publishing as state |

`EnergyManager` is a hosted subject. It writes only its own state and that of the subjects below it. Commands to chargers are only sent by `Loads/Chargers/ChargerCommands`, only `Control` asks for them, and the simulation cannot reach it. The test `CommandAccessTests` checks this on the compiled assembly. The only other call that writes anything is `IConfigurationWriter.WriteConfigurationAsync`, which saves the car that the owner has picked, or the mode after the car was unplugged, in the configuration file of the manager.

#### Load contract

The types in `HomeBlaze.Energy.Loads` and `Loads/Setpoints` describe a load without any reference to the manager. Only `FlexibleLoadMode` is public, because it is a setting:

| Type | Meaning |
|---|---|
| `FlexibleLoadMode` | `Off`, `Normal` (runs by itself), `Optimize` (follows the surplus), `Fast` (maximum now) |
| `LoadPowerModel` | What a load can draw: `ContinuousPowerModel` (minimum, maximum, step) on 1 or 3 phases |
| `LoadSetpoint` | `Off`, `Normal` or a power |
| `ISteeredLoad` | A load that reports what it can draw and whether it is ready, and takes setpoints |
| `LoadChanges` | What a load must know to give its device back. Only the load can read it, its caller saves it |
| `LoadControlStatus` | What a load can draw now, and what somebody else has switched off or limited at its device |

`ChargerLoad` is the only kind of load. It is a continuous load from the lowest current that the charger reports, or 6 A, to the maximum current in steps of 1 A, calculated with the `voltage` of the site per phase, 230 V by default. Its change threshold is one step. At least one is required.

`ISteeredLoad.ApplyAsync` gets the last saved `LoadChanges` and reports new ones before each command, so a load keeps nothing that would be lost in a crash. The documentation of the interface lists what a load must guarantee.

**Giving a charger back.** What a charger reports can be older than the last command, so every decision looks at the age of the reading (`ILastUpdatedProvider`):

- A reading shows the result of a command only when it was requested at least `reportingDelay` after it.
- The maximum current of the owner is taken over once, before the first current is sent, and kept until the charger was given back. Another one is only the owner's when no command explains it. Once two readings have shown the last current that was sent, the earlier ones do not count anymore. A current that was sent in the last minutes cannot be told from the result of a command, so the owner then gets back the last one that is certain.
- What cannot be corrected later needs two readings that agree, both late enough after the last command to show its result: the current of the owner, and that a pause or a current was undone. After an interruption a cloud can show an old state once more.
- Without `maximumCurrent`, a car never gets more than the owner has set at the charger, because this can be what protects the fuse.
- A paused car is resumed only after two readings show a current that is low enough.
- Saved changes carry the serial number of the charger, if it reports one. While the charger has another number, they are kept and nothing is sent because of them. When the number returns, because it was only mistyped, they are used again and the charger is given back by the normal rules. A charger whose number cannot be read, because its library throws, is left alone like one that cannot be reached.
- Each command checks before it is sent that the serial number is still the same.
- Damaged saved changes still resume the car, but its current stays as it is.
- Giving back resumes the car and restores the current independently of each other, in every call, until the charger shows both.

**Chargers from a device library** need no reference to the energy manager. A subject that implements `IVehicleChargerState` and whose `ChargingPower` and `IsPluggedIn` are recorded by history can be used as `chargerPath`. Its `ChargingPhases` give the phases, and with `IVehicleChargerCurrentLimitState` it also provides the lowest and highest current. Steering it needs `IVehicleCharger`, `IVehicleChargerCurrentLimitState`, `IVehicleChargerCurrentLimitController` and `ILastUpdatedProvider`, which must be the time at which the values were requested. Other kinds of loads derive from `FlexibleLoadAdapter`, which only `HomeBlaze.Energy` itself can do for now.

**Cars from a device library** implement `IVehicleChargingState`, whose `BatteryLevel`, `ChargeLimit`, `IsPluggedIn` and `IsCharging` are recorded. The write time of `BatteryLevel` is the time at which the car measured it. With `ILastUpdatedProvider` a car also tells when it has measured an unchanged level again, and with `IVehicleBatteryCapacityState` how large its battery probably is.

#### Energy balance

The base load is what the house consumes without the managed chargers. It is the part that no manager changes, so every variant of the house has the same one:

```
pv          = production - (production includes the battery ? battery : 0), not below 0
consumption = grid + production + (production includes the battery ? 0 : battery) + what pv was below 0
base load   = consumption - power of the managed chargers, not below 0
```

An inverter without sun draws some power, which makes `pv` slightly negative. It counts as consumption. What had to be raised to 0 is summed up (`NegativePvEnergy` and `NegativeConsumption` of `Comparison`), because large values reveal a wrong sign or a missing meter. All meters and batteries are added up, and the level of several batteries is weighted by their capacity.

#### Surplus

```
surplus = power of the loads that follow the surplus - grid - residual power - battery term
```

A load follows the surplus when it is in mode `Optimize` and ready. Its power counts as available, because it would be exported without the load. The power of all other loads stays in the meters like any other consumption.

| Battery level | Battery term | Rule |
|---|---|---|
| No battery | 0 | `NoBattery` |
| Below `priorityLevel` | The discharging power, plus what is missing from the charging power to `maximumChargePower` | `ChargesFirst` |
| From `priorityLevel` on | The battery power: discharging reduces the surplus, charging adds to it | `SharesWithLoads` |
| From `bufferLevel` on, when below 1 | That of the row above for the same level: below `priorityLevel` the first one, otherwise the second one | `KeepsLoadsRunning` |
| From `bufferStartLevel` on, when below 1 | The same | `StartsLoads` |

#### Live values

`SiteReader` reads the grid meters and batteries with the same signs and the same rule for an idle battery as the simulation. The result is either complete or names every missing input.

**Age.** A value counts for 3 minutes after the later of its last write and the last update (`ILastUpdatedProvider`) of its device, which is the nearest subject at or above it. A value that stays the same is not written again, so without `ILastUpdatedProvider` it counts as silent after 3 minutes. A calculated value, such as a sum or a property of a virtual subject, is as old as the newest of its values from one device, and across several devices as old as the one that has been silent the longest. The power of a load counts for its `reportingDelay` plus 1 minute when that is longer. A value whose device is disconnected (`IConnectionState`) is missing at once. So is a calculated value that reads the connection of a disconnected device, also when the calculation then leaves that device out.

**Meters that stand still.** A device can report the same power for hours although it is wrong, and a car would then charge from the grid. The grid meters count as missing until one of them changes in two cases:

- **The loads change, the meters do not.** The measured power of all loads together differs by at least 1 kW from the first one that was read at least a minute after the last change of a grid meter or battery, and a minute later still none of them has changed. The sum counts, so one car can take over from another. Many small steps count as well.
- **Exactly the same power for too long while a load runs on surplus.** The limit is 10 minutes, and 15 minutes while all batteries rest. Each battery rests with at most 120 W in both directions, because a battery uses some power itself: one that is idle but awake reports about 60 to 110 W for hours. A change within these 120 W does not count as a change of the battery either. In a real house a healthy meter never showed the same power for more than about 5 minutes. The time does not run while a battery works and the grid power is below 300 W in both directions, because a battery can keep it at the same value near 0 for more than an hour.

This has limits. A grid meter that stands still near 0 next to a working battery is not noticed until the battery rests, but the battery then shows what is missing. A battery that reports more than 120 W while it rests counts as working. Of several grid meters, one that changes is enough. A coarse meter, for example with steps of 100 W, can show the same power for more than 10 minutes in a quiet house. A battery that works with less than 120 W can keep the grid power at exactly the same value for more than 15 minutes. These are false alarms, and the loads are then given back until the grid power changes.

**After a command.** The grid meter shows a new charging power at once, and a charger behind a cloud up to a polling interval later. After a command, a load therefore *settles* until `LoadPowerReader` gets a reading that was requested at least 30 s after the command, at most for its `reportingDelay` plus 30 s. The allocation then holds all loads, see below. This needs a charger that follows a command, and whose cloud shows it, within these 30 s. A car that needs longer can cause needless corrections. Without such a reading, the power of the load is unknown also afterwards. It counts in the surplus with the least that the last reading, the setpoint and the measured draw allow.

Grid, battery and chargers are polled at different times. While a load changes its power, the surplus can be wrong by this change until all of them have been polled. The values are not smoothed, because the change interval and the delays of the allocation are longer than that.

#### Allocation

`Allocator.Allocate` decides every 30 s of simulated time. The result depends only on its arguments, not on the order of the loads. The timers of a load are part of the `LoadState` that each decision returns and the next one gets.

1. **Off.** Loads in mode `Off`, and loads that are not ready (no car plugged in), are off.
2. **Fixed power.** Loads in mode `Normal` or `Fast` get their maximum by priority, whatever the surplus is. Only circuits limit them.
3. **Order.** The loads that follow the surplus are sorted by priority. Those with the same priority form a group. In a group the running loads come first, the one that is ready longest before the others. Then the waiting loads follow, the lowest fill level first when all of them know it, otherwise the one ready longest. A charger reports the charge level of its car when one is configured in `vehicles` and its level is known.
4. **Minimum powers.** In this order, the surplus has to cover the minimum power of each load after the minimums of the loads before it. This decides which loads run, see the delays below. So a load with a lower priority starts as soon as the surplus covers all minimums up to its own, even when the loads before it could take more than their minimum.
5. **Held loads.** A load whose power changed less than `changeInterval` ago keeps its power, whatever its priority is. A higher priority waits that long instead of drawing from the grid.
6. **Loads that draw less** than they get take only what they draw, see below.
7. **The rest** goes to the groups one after the other, and evenly to the loads of a group, rounded down to the steps of each load. What is left of the rounding goes to the first load that can use a whole step. A change smaller than the change threshold is not made, except to or from the maximum power.

**Delays.** A waiting load starts when its minimum is covered and its circuits have room for it for `startDelay` without interruption, and `minimumOffTime` is over. A running load stops when nothing has covered its minimum for `stopDelay` and `minimumOnTime` is over. Until then it runs at its minimum. With `whenNoSurplus` set to `Minimum` it starts without surplus and never stops for the lack of it. The minimum of a running load can be covered by the surplus, by the battery from `bufferLevel` on, or by the surplus together with `allowance`. Only the surplus, or the battery from `bufferStartLevel` on, can start a load. An unplugged car resets all timers.

**Settling.** While a load that follows the surplus settles, the surplus is uncertain. All loads that follow the surplus then keep their setpoint, no load starts or stops, and `startDelay` and `stopDelay` stand still. Only a circuit without room reduces a load meanwhile. A setpoint calculated from an assumed power would be wrong by the few percent that a car draws more or less than its setpoint, and each reading would correct it back. The simulation knows every power at once, so its loads never settle. Next to a car that gets many commands, a second one starts later: with clouds that change all the time after about 10 minutes instead of 5.

**Draw rule.** A load that draws less than its setpoint by at least the threshold for `stopDelay` takes only its measured draw from the surplus, so the others get what it leaves. The threshold is the change threshold, at most half of the minimum power. The load returns to its setpoint as soon as it draws it again. A load that draws less than the threshold itself counts as full: it waits at its minimum power and can resume at any time. It stays known as full while it is off, so after a cloud it does not hold back another car.

**Circuits.** Circuits form a tree through `parent`. A load counts in its circuit and in all circuits above it, with its setpoint. In a circuit with `isEnforcedByDevices` it counts with its draw when it draws less, and a load with fixed power is not held back, because the devices keep the limit. All loads are assumed to be on the same phases, so a one-phase load counts three times in a current limit compared to a three-phase load of the same power. A reduction for a circuit waits for no delay. A load that the allocation does not plan with, such as one that cannot be reached or is left to its owner, takes its power from the circuit first (`CircuitUse`): what a reading shows or, without one, the most that was last known. A command counts with it once it has arrived. `EnergyControl/Chargers` keeps the power over a restart. A charger that was never known counts with nothing, and what changes while HomeBlaze does not run is only known after the next reading. In the simulation the cars never draw more than the circuits carry, whoever keeps the limit, also in the house without a manager.

Every decision has a reason, which each load shows as state together with the end of its delay:

| Reason | Meaning |
|---|---|
| `SwitchedOff` | The mode is Off |
| `NotReady` | No car is plugged in |
| `Normal`, `Fast` | The mode is Normal or Fast |
| `OnSurplus` | The surplus covers at least the minimum |
| `OnBattery` | The surplus does not cover the minimum, but the battery level allows it |
| `OnGridAllowance` | The surplus covers the minimum only together with the allowance |
| `WaitingForSurplus` | Off until something covers the minimum |
| `StartingSoon` | Enough surplus, the start delay runs |
| `StoppingSoon` | Too little surplus, the stop delay runs |
| `KeptRunning` | Too little surplus, the minimum on time runs |
| `WaitingAfterStop` | Enough surplus, the minimum off time runs |
| `KeptAtMinimum` | Too little surplus, but the load is set to stay at its minimum |
| `LimitedByCircuit` | A circuit has no room for more |
| `DrawsLess` | The car draws less than it could get, for example because it is full |
| `BelowMinimumLevel` | The car is below its `minimumLevel`, so it gets the maximum now |
| `UnknownLevel` | The level of the car is not known and `whenUnknown` is `Fast`, so it gets the maximum now |

#### Control

`ControlWorker` runs a step every 30 s and after every change of the configuration, and only while the control is switched on or something must be given back. `ControlLoop.Step` reads all loads and meters, uses the same `SurplusCalculator` and `Allocator` as the simulation, and hands each setpoint to the `LoadController` of the device. It never waits for a device.

**Calls.** Each device gets one call at a time, in the background. It is canceled after 2 minutes and abandoned 30 s later. There is at most one call per `changeInterval`, and never more than one per minute. Only giving back does not wait for the `changeInterval`. The same setpoint is only sent again after the load has settled. While calls fail or have no effect, each next one waits twice as long, up to 30 minutes, or 10 minutes while a device is given back. A device that can be reached again is tried at once. After three failures in a row, a device is given back and left alone for an hour. Failures while it cannot be reached do not count. When the state of a device cannot be saved, for example because the folder is read-only, the device is given back as well, and it is tried again after 10 minutes. A device that fails does not hold the others.

**States of a device:**

| State | Meaning | Goes to |
|---|---|---|
| `NotControlled` | It runs by itself, and nothing is left to undo | `TakingOver` when it is ready, in mode `Off` or `Optimize`, and the control is on |
| `TakingOver` | The first call runs. Its settings are saved before the first command | `Steering` |
| `Steering` | It follows the setpoints | `GivingBack`, `KeptOff`, `LeftToOwner` or `Refused` |
| `GivingBack` | It was asked to run as its owner has set it, again and again until it has shown that | `NotControlled`, or `Steering` when the control is on again |
| `KeptOff` | The control has ended in mode `Off`, or the device is not ready in this mode, for example because it is locked. The device stays off, and the saved settings stay too | `GivingBack` when the mode changes, `Steering` when the control is on again |
| `LeftToOwner` | Somebody else has paused it, shown by two readings. Only its limit is restored | `TakingOver` as `externalChange` says |
| `Refused` | It has refused three calls in a row. It is given back | `TakingOver` after an hour, after the mode changed or with the next car |

**Giving back** happens when the control is switched off, when the configuration is invalid, when a load is removed or leads to another charger, when a car is unplugged or the charger is not ready, in mode `Normal`, and when the manager or the host stops. When the host stops, all managers do this before any device is stopped: the host waits for them in `IHostApplicationLifetime.ApplicationStopping`. Then all devices get one call at the same time, for at most 8 s, and the next start does the rest. With an unexpected error in a step, the devices keep their setpoints for 3 minutes and are then given back. The message names the load that has caused it.

**Saved settings.** `EnergyControl/Devices` in the data folder has one file per device with what is needed to give it back. It is written before each command and deleted when the device has shown that everything is undone. A write goes to a new file that replaces the last one, and after a crash the latest complete one of both counts. With a damaged file, the car is resumed and its limit stays as it is. `EnergyControl/Chargers` keeps what is known about each charger and the charge level of its car over a restart. The power that the car could draw last is also there, because it still counts on a shared cable when the charger cannot be reached after a restart. These files are few and small, and they stay when a charger is removed, because one that comes back must still be known. Do not delete the folder `EnergyControl` while a device is controlled: a paused car would stay paused, and the limit of its charger would be lost.

**What a file belongs to.** A file belongs to the serial number and the type of a device, and to its path only as long as the device has reported no number. So a device that was renamed, moved or got the name of another one is still found, also without control, and nothing has to be moved. When a device reports its number late, what was saved by path meanwhile is added to the file with the number, and the settings of the owner stay those that were known before. A device without a number that was renamed is not found: when its load has another device without a number then, the car is resumed, and its limit stays as it is. When several entries in HomeBlaze are the same device, the load with the last known path controls it, and the other one says why it does not.

**Who gives a device back.** `HandBackRule.Decide` decides it, by the manager that has steered the device last:

| That manager | Its load for the device | What happens |
|---|---|---|
| Exists, whatever its mode is | Not in mode `Off`, removed, or leads to another device | It gives the device back at once |
| Exists | In mode `Off` | The device stays off until the mode changes |
| Exists | Any | Every other manager, such as a copy of the configuration file, leaves the device alone until it controls the device itself |
| Gone for less than 5 minutes | Any | Nothing happens, because it can still be loading |
| Gone for 5 minutes | A manager whose `mode` is not `"Simulation"` has one in mode `Off` | The device stays off, because it can be the same manager with another name |
| Gone for 5 minutes | No such load | Any other manager gives the device back, also one that only simulates |
| Any | The device cannot be found | It is given back when it is there again. Until then, its load names its serial number when another device is at its place, and the manager names it when it has no load |

**When the control ends:**

| What ends it | The car | The next start |
|---|---|---|
| Switched off | Charges by itself within a minute or two, and the command is repeated until the device shows it | Goes on with it |
| Load removed, other charger in `chargerPath` | The same for the former device | The same |
| Invalid configuration | As switched off, and `Control` is `Error` | The same |
| Values missing | 3 minutes nothing, then what `whenDataMissing` says. At once when the meter stands still | The same |
| Host stops, manager removed | Gets one call to charge by itself | Goes on, or gives back when the control is off |
| Host killed, power failure | Stays as it is | Goes on, or gives back when the control is off |
| Unexpected error in a step | Keeps its setpoint for 3 minutes, then charges by itself | Goes on |
| Mode `Off`, in all of these cases | Stays paused | Stays paused until the mode changes |

**Notices.** `ControlPublisher` shows what an owner should know one by one (`ControlNotices`) at the manager and at each load, and as one text (`ControlMessage`). Each sentence is written once, in `ControlTexts`: the page shows it as it is, and a message to the phone puts the name of the wallbox before it. `LeftDevices.Forget` deletes what is saved about a device that cannot be found, after the owner has said that he has checked it.

**Two managers** cannot share a device or a grid meter. The second one shows an error and controls nothing. When the first one only gives its devices back, the next one waits for that.

**Late clouds.** A cloud can show the power from before a command for some minutes, also when it was asked long after it. Such a reading would look as if the command had no effect, and the power would swing. So while a reading still shows the former power, or what the command before the last one had asked for, and not what was asked for now, it counts as old, at most until the `reportingDelay` is over.

**Missing data.** When a meter is missing, the setpoints stay for 3 minutes. A meter that was silent for so long already, or that stands still, counts at once. Then each load in mode `Optimize` does what `whenDataMissing` says, within the limits of its circuits, until the data is complete again.

**Circuits that only the manager protects.** A device can draw its old power until a reading has shown the lower setpoint. So another load only rises when there is room for that, and what a device draws although its setpoint is lower is taken away from the others. A device that is given back gets the limit of its owner, whatever the others draw. While the loads that the manager does not limit can together draw more than such a circuit carries, the state of the manager says so (`UnprotectedCircuits`). Loads count with the limits of their owners, and not while they stay off or when no car is plugged in at a manager that is active.

**Paused in mode `Normal`.** In this mode, a load is as without the manager, so a pause of the owner stays, whatever `externalChange` says. Only the limit is lowered when a circuit gets short. A car that the manager itself had paused before the change to `Normal` is resumed. As long as no two readings have shown a car running after the last command of the manager, a pause counts as its own, because the command can have got lost.

**A new serial number.** A charger whose serial number was never known runs by itself for 15 minutes, as its owner has set it, when a known charger cannot be found. Its number can be the mistyped one of that charger, and the charger of somebody else would stay paused after the correction. The measured power counts in its circuits meanwhile. This starts with its first answer and survives a restart. It ends at once when no known charger is missing anymore. It begins again when the charger was not followed for more than 2 minutes before it was over, for example because the host was down, or when another one was at its place meanwhile. A charger that is known, for example after a correction, is controlled at once, and so is a new one while all known ones are there. When a charger is back at its place, those that became known there only while it was away are forgotten, so that the same wrong number waits again the next time.

**Messages.** `ManagerNotifications` follows the events and the published state of the control, on its thread but without waiting for a recipient, and its errors never reach the control. An incident begins with an event, is told when it has lasted for its delay, and ends when it has been solved for 10 minutes. Incidents of a load end when its car is unplugged, except for an outage of its charger and a state that cannot be saved. `MessageQuota` allows one message and one about the end in 24 hours per kind and load, or per kind for the whole manager, and counts the incidents that are not told. The next message after the 24 hours names their number, and an incident that still goes on then is told. A problem that comes again within the 24 hours is told when it has lasted for 3 hours, and the 24 hours begin again. After a day without one, the count starts again. Plugging in and unplugging are not limited. Switching the control off ends all incidents but not the 24 hours. A restart forgets both, so a problem that goes on is told again after it. A message counts as delivered when one recipient got it. Otherwise it is tried again after 5 minutes and then after ever longer times up to an hour, as long as the incident goes on. The message about the end is tried again in the same way until the incident begins again.

**Starting a paused car.** A charger has to show a lower current in two readings before the car is resumed, and each lower current starts this again. A paused car therefore always starts with its minimum, and gets more when it charges. Behind a slow cloud the start takes up to about 6 minutes. A car that was paused and draws nothing for 5 minutes after it was resumed "did not start". It then stays on until it is unplugged.

#### Simulation

**Recorded values.** `TimelineReader` reads the time-weighted average of each value in steps of 30 s from all history stores. A step counts as covered only when grid, production, batteries and chargers are known. Steps that are not covered count in no variant, so all three always cover the same time. What the real battery gains or loses meanwhile does not count either. Two gaps are filled: a battery without a power counts as 0 W as long as its level has changed by at most 1 % since its power was last known, because many batteries report nothing while they are idle, and a charger without a value counts as 0 W while no car is plugged in. A battery level more than 0.05 outside 0 to 1 counts as missing, because devices report a wrong one now and then. When the levels of a read piece are known for at least an hour and more than half of them are outside, it is a configuration error, such as a level in percent.

**Late chargers.** The house meter shows a starting car at once, the charger up to its `reportingDelay` later. Without care, the car would count as base load for this time. So the steps within this delay before a change of at least 500 W, and the step of the change, take the base load from before.

**Sessions.** A session lasts from the plug in to the unplug. Unplugged for less than 3 min continues it. A simulated car arrives and leaves when the real one did, wants the energy the real one got, and draws at most the highest 15 min average of the real session. What it still lacks when it leaves is its missing energy. What a car wants that is still plugged in is not known. It is assumed to be the average of the earlier sessions of this charger with at least 1 kWh, 10 kWh without any, or what it has already got if that is more. A car that has charged and then stopped for half an hour is full, unless its level, the last one it reported and what was charged since, is known and more than 5 points below its charge limit. Results with an assumption are marked as preliminary, and the simulation is repeated from the plug in once the car has left.

**Charge levels.** With `vehicles`, a session has the only car, or the one that has reported a plug for at least half of the time. Only when this fits none or several of them, their charging decides. A car is at one charger at a time: when it begins to report its plug, after more than 5 min without it, within 6 min after a single plug in, or later while a single session is open, it counts there and not in the sessions at the same time. This is undone when it says for more than 5 min that it is unplugged while the session goes on. The simulated car comes with the level that the real one had, which is the first one it reported after the plug in, less what was charged until then, or the last one from before when it is newer than the last drive. The simulated manager knows less: it only gets the level of the simulated car at the times at which the real one reported, and calculates it in between. `VehicleLevelEstimator` adds the energy since the last reading with `efficiency` and `capacity`, up to the charge limit. The level is unknown after a drive without a new reading, when more was charged than fits, when the car says that it is not plugged in, and when its level rises by less than half of what the energy explains, from 15 points on. Below `minimumLevel` the load asks for its maximum, and stops to do so half a point above it. The same estimate with the readings and the energy of the real car is **Vehicle Level** of the load, which is a state and recorded. There is only one, in `VehicleTracker`, which the page shows and the control uses. It goes through the recorded session again for each estimate. The energy since the end of the recorded time is what the control has measured. What the control has seen itself, the plug and the energy since, also counts alone as long as the history has no session: for a minute or two after a plug in, after a restart until the first results, and when there is no history. It is saved, so that a nearly empty car does not have to wait after a restart. A car that was unplugged for less than 2.5 minutes is still the same one, and its level stays known as long as the history has the session that was interrupted. Without one, for example right after a restart, and after a longer time it can be another one: the level is then unknown until the car reports again.

**Virtual house.** The battery takes what PV leaves after the house and the cars, within its capacity and charge power, and covers a deficit down to its reserve. It never exchanges energy with the grid. Its losses are divided evenly between charging and discharging. The grid covers the rest. Both simulations start with the first recorded battery level. Each decision uses the flows of the step before, as a real manager only knows the past.

**Following the present.** `SimulationWorker` updates every minute and after each change of the configuration. The simulation ends behind the present by the longest `reportingDelay` plus at least 30 s, and never beyond what all recording stores have written. A store that has recorded nothing for 15 min or does not record anymore does not hold it back. It reads the history in pieces of about a day and keeps its state, so an update only adds the new time. It starts again when a setting that matters has changed, when the stores have recorded more of the simulated time than their answers contained, for example because one of them was restarting, and at midnight without a `simulationStart`, as the first day then moves. The phases and all other settings apply to the whole simulated time, only the modes do not.

**The real manager.** History records three values for the simulation: `IsControlling` of the manager, and `RecordedMode` and `RecordedControl` of each load. History records only changes and no configuration, so they begin as null after a start and get their value once the stores record. Where `IsControlling` or the mode is not known, the last known one goes on. For the time before the first recorded mode, that one counts, and the present one only as long as none was ever recorded. So a change of the mode does not change the past and calculates nothing again. `RequestedPower` and `ControlReason` are recorded as well, and the periods of the real car (`LoadProfile.Periods`) have these reasons. In a step in which the manager was active:

- The cars of the house with a manager draw the recorded power, but not when another manager was the active one. Its battery and its grid stay simulated, so the errors of the model are the same in both houses and cancel out in the saving, and nothing jumps at a switch.
- A simulated car that got less than the real one before the switch makes up for it with the simulated manager while the real car does not charge. It never gets more than the real one.
- A car that the manager always held back can draw more than was ever recorded. Without a manager it then charges with what the cars before it drew, or with the maximum of the charger. Its maximum is known when it drew clearly less than it was asked for.
- A plugged in car that does not charge counts as full after half an hour only when the manager let it charge.
- A load can also run by itself while the manager is active, for example because a meter is missing. `RecordedControl` is then `NotControlled` or `LeftToOwner`, and the car was not held back. In `GivingBack` and `Refused`, the charger can still hold the last limit.
- Where neither such a state nor a requested power is known, for example because the charger is given back or the entry of the load was renamed, the car may have been held back, and the points about the maximum and the full car apply.

**Another active manager.** `OtherManagers` finds all other managers of the installation with a load for the same charger, whatever its name and whether they are active now. For each step and charger, the one that was active counts. The last four points above, the reasons of the real car and the deviations then are as for the active manager itself, so all managers have the same house without a manager. Only the house with a manager follows the own settings. `OtherActiveShare` of each day and session says how much of the time this was.

#### Results

```
saving = cost without manager - cost with manager
       + (battery change with manager - battery change without manager) * average import price
       - (missing energy with manager - missing energy without manager) * average import price
```

- **Cost** is the imported energy at the import price of each step minus the exported energy at its export price. The time zone of the server decides which price applies and where a day begins.
- **The states** of `EnergyManager` hold the **Saving** and the time that it is for. They are recorded, so a [HistoryChart](../../HomeBlaze/Data/Files/Docs/administration/widgets/history-chart.md) can show them. In the Browser and in charts, the sign next to an amount comes from the language of the computer and not from `currency`.
- **The average import price** is the average over the covered time.
- **The tab [Check](#check-can-i-trust-the-numbers)** compares the simulation to the recorded house: the one without a manager, or on days on which the manager was active, a virtual house whose cars charge exactly as the real ones (`DayResult.Reference`). It leaves out the days with a car that is still plugged in.
- **The source of the energy of a car:** the base load takes PV first, then the battery. The cars share what is left of PV, then of the battery, then the grid, so a car is charged with what it causes on top of the house.
- **`Comparison`** on `EnergyManager` holds everything without rounding, with the results of each day and each session. It is no state, so it is not recorded. The page and the widget read it. For the last 31 days it also has the course of each day, with every time in which a car did the same for the same reason.

While some values are missing for more than 5 % of the time, the status names them with their share. Without a single covered step there are no results at all, because zeros would look like one.

#### Decisions

- **Simulation before control.** Everyone can see with their own data what the manager would do before it may send a command. Control uses the same `SurplusCalculator` and `Allocator`.
- **Two simulations instead of one.** The saving is the difference between two simulated houses and not between a simulation and reality, so most errors of the models cancel out. The deviation shows what is left of them.
- **The meters are not the house with a manager.** While the manager is active, its house in the comparison still has a simulated battery and grid. Otherwise the whole error of the model would show as a lower saving from the day on which the control is switched on.
- **Missing energy is valued.** Otherwise a manager that never charges would save the most. So the saving for the whole time contains it. A single charge or day has a saving only when the cars got the same energy on both sides, because a car can make up for a day without charging on another one.
- **One central allocation** instead of a controller per load, so every decision can be explained and tested as a pure function.
- **Long delays by default**, because chargers are often read through a cloud with a delay of a minute or two, and cars do not like to be switched often.
- **The running load of a group keeps running**, also when the other one becomes emptier. A changing order would pass the stop delay back and forth.
- **No limit for a car that draws less.** It only counts with what it draws. A limit would throttle cars that always take a share of what they are offered.
- **Required settings without a default.** The capacity and powers of a battery and both prices are required, because any default would silently give a wrong saving. For the same reason an unknown setting is an error.

#### Known limits

- **While HomeBlaze is not running,** nothing gives a device back. A car that the manager has paused stays paused until the next start when the host is killed or loses its power.
- **Renaming, moving or removing the file of an active manager** gives the cars back for about a minute, until the next manager takes over. This also counts for a cable that only the manager protects. Do it when no car is charging.
- **A manager whose `mode` is `"Simulation"` and that keeps a car off** gives the car power 5 minutes after the manager was renamed or moved, because it looks like a copy then. **Back to simulation** on the page leaves `mode` at `"Active"`, so this only counts for a file that was changed by hand.
- **While HomeBlaze stops,** it waits at most 8 s until every wallbox has taken its settings back. Docker kills a container 10 s after it was asked to stop, and HomeBlaze also has to write its history in this time. With a slow cloud, give it more with `stop_grace_period: 30s` for the service `homeblaze` in the compose file. What a cloud has not accepted after 8 s is done at the next start.
- **Two installations with the same data,** such as a copy of the data folder that is started on another computer, steer the same chargers against each other. Switch the control off in one of them.
- **Resumed by the owner.** The manager cannot see that somebody has resumed a car that it holds off, and pauses it again. Choose "At once, as today" on the page instead.
- **Limits that only the manager protects** count only while the control is on. Giving back restores what the owners have set at each charger, also when this is more than the cable can carry together. The manager then shows a warning. In rare cases, a wallbox without a connection still takes its settings back although this was reported as failed: its car can then draw up to the limit of its owner, but until the wallbox answers again, the manager only counts what the car could draw before.
- **Two full cars that start to draw again at the same time,** for example to preheat, can together draw more than a cable that only the manager protects for 2 to 2.5 minutes, until their wallboxes have shown it and follow the lower limits.
- **A wrong serial number at the first setup** cannot be told from the right one. If a charger with it answers, the manager controls it at once. Check that the plug and the power of the charger follow your car before you switch the control on.
- **A wallbox that you replace or remove** stays known. The next new one therefore runs by itself for 15 minutes before it is controlled, once.
- **Another charger that was already controlled.** When a wrong serial number stays for more than 15 minutes, that charger is controlled too, and after the correction it stays as it is. The load then names its serial number.
- **Clouds that are late.** When a new power is visible later than the `reportingDelay`, the power of a car can swing. A longer one helps, but the manager then also reacts later to a wallbox that does not follow.
- **Cars are simple.** They draw a constant power until they are full. Real ones get slower near the end, and some do not resume after a pause.
- **Chargers are fast.** They follow a decision in the next step of 30 s, real ones behind a cloud need longer.
- **One value for the whole time.** The maximum current is the current one, not that of each session. The number of phases is the recorded one of each session when a car is configured in `vehicles`. Otherwise, and for sessions without a recorded number, it is the current one as well, so with cars of one and of three phases at the same charger the results change with the last car.
- **Old charge levels of cars.** Earlier versions recorded the level of a car with the time at which it arrived, and not with the time at which the car measured it. In sessions from that time, a level from before a drive can look like one from after it.
- **A guest can get more than it should.** While your own car is below its minimum level and nobody has chosen **A guest**, the energy manager takes the guest for your car and charges it at full power, until it finds out. With a car that reports every minute, a guest gets up to 17 % of a battery this way, with one that reports every 4 hours or less up to two thirds. A car that says that it is not plugged in prevents this, some minutes after the guest has come.
- **Two cars that change places within 2.5 minutes** count as one, so when you pick the second car, its level contains the energy of the first one until it reports its own.
- **The simulation ignores the choice of a car.** With a single car in `vehicles` it assumes this one in every session, also when a guest was chosen, unless the recorded energy does not fit into it.
- **A level that was confirmed after a drive** without having changed is unknown in the simulation, because history only records changes. The real level knows it.
- **Two cars at two chargers**, with both set up at both, are told apart by the first report after a plug in, for which one car that reports at least every 5 min is enough. It stays unknown which one is where when both come home within 6 min and none reports in between, and when both report later than that while both are there. A car that begins to report its plug within 6 min after the other one came home counts there, even if it is plugged in somewhere else, until it says that it was unplugged.
- **Energy that the manager withheld.** When a car leaves with less because the manager let it wait for the sun, nobody knows how much it would have taken. Both houses then count with what it got, so the saving is right for this energy, but the missing rest does not show.
- **The first minutes after a start.** Until history records, about a minute, the results use what was known before the restart.
- **Power outside of a session.** What a charger reports before the plug in or after the unplugging, usually less than 0.1 kWh, counts as missing energy of the simulated cars, also while the manager is active.
- **A deleted manager.** The time in which it was active counts for the others as a time without a manager, see [Compare several settings](#compare-several-settings).
- **Recorded PV is not possible PV.** When the inverter throttles the panels, for example because of a limit for exports, the simulation does not know what they could have delivered, and the saving is too low.
- **Frozen values look like real ones.** A device that keeps its last value when it loses its connection counts as covered.
- **A value that never changes** after the start of HomeBlaze can be missing in history. Its time then counts as not covered.
- **Wrong signs** of a battery that is part of the production show only on the tab Check, and only after several days.
- **Results can change after a restart.** They are calculated again from history, which can then contain values that arrived late.
- **Stopped history.** When all history stores stop, the results stand still and the status stays Running. **Simulated Until** shows how old they are.
- **Circuits know only the loads of the manager.** The limit of a whole house is therefore not safe with them. `CircuitInput.UnmanagedPower` is prepared for other consumers. With other consumption that keeps moving across the limit, a load may never start, because the room must last for the whole `startDelay`. A shorter one helps.
- **One fixed voltage.** Power and current are converted with the `voltage` of the settings. The real one moves by a few percent, and the power of the wallbox with it, which the meters correct in the next cycle. The library for Wallbox chargers and the simulated house of the demo always calculate with 230 V, whatever the setting is.
- **Rounding in a group.** With the same priority, the car that is plugged in longer can get one step more than the other, 0.7 kW with three phases.
- **A car that suddenly wants more.** A car that drew less than it could get can draw the difference from the battery or the grid until the next decision, up to about 7 kW for one step.
- **Power from the allowance** comes from the house battery first while it is above its reserve, because the manager does not steer the battery.
- **Cars that are never all unplugged.** While any car is plugged in, every update calculates again from the first plug in of the sessions that overlap. A charger that always reports a car, or two whose cars are never both away, makes one endless session. The results then stay preliminary, and after a year each update, once a minute, takes one or several seconds, depending on the computer.
- **Battery levels that were recorded in percent** for most of a day stop the updates until `simulationStart` is after them, also when the device reports them correctly now.

## Related

- [Subjects, Storage & Files](../../HomeBlaze/Data/Files/Docs/administration/subjects.md): where the file belongs and how HomeBlaze reads it
- [Paths](../../HomeBlaze/Data/Files/Docs/administration/paths.md): the addresses of devices and values
- [HistoryChart](../../HomeBlaze/Data/Files/Docs/administration/widgets/history-chart.md): the saving or a simulated power over time on a page of your own
- [Virtual Subjects](../../HomeBlaze/Data/Files/Docs/administration/virtual-subjects.md): a value that no device reports directly, such as the sum of two others
