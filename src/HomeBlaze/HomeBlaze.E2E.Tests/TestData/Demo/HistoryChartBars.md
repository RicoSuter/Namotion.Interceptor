---
title: History Chart Bars
---

# History Chart Bars

:: HomeBlaze.Samples.Motor#barmotor Name=BarMotor TargetSpeed=900 SimulationInterval=00:00:01
::

:: HomeBlaze.Samples.Motor#fastmotor Name=FastMotor TargetSpeed=1800 SimulationInterval=00:00:00.1
::

:: HomeBlaze.Samples.Motor#idlemotor Name=IdleMotor TargetSpeed=0 SimulationInterval=00:00:01
::

:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Height=200
::: Series Path=barmotor/Energy Label="Daily energy"
::

:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Kind=Bar Height=200 ShowLegendValues=true
::: Series Path=barmotor/Energy Label="Taken"
::: Series Path=barmotor/Energy Label="Fed in" Negate=true
::

:: HomeBlaze.History.Components.HistoryChart Range=1h Bucket=10s Height=200 ShowLegendValues=true
::: Series Path=barmotor/Power Label="Integrated power" Aggregation=Integral
::: Series Path=barmotor/Energy Label="Counted energy" Aggregation=Delta
::

:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Kind=StackedBar ShowValues=true Height=200
::: Series Path=barmotor/Energy Label="Self"
::: Series Path=barmotor/Energy Label="Exported"
::: Series Path=barmotor/Energy Label="Imported" Negate=true
::

:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Kind=StackedBar Height=200
::: Series Path=barmotor/Energy Label="Running"
::: Series Path=idlemotor/Energy Label="Idle"
::

:: HomeBlaze.History.Components.HistoryChart Range=1h Bucket=10s Kind=Area Height=200
::: Series Path=barmotor/Power Label="Motor power"
::: Series Path=fastmotor/Power Label="Fast power"
::

:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Kind=Bar Height=200
::: Series Path=barmotor/Power Label="Peak power" Aggregation=Maximum
::

:: HomeBlaze.History.Components.HistoryChart#axisedit Range=7d Bucket=day Aggregation=Delta Kind=StackedBar AxisMinimum=-1000 Height=200
::: Series Path=barmotor/Energy Label="Axis edit"
::

:: HomeBlaze.History.Components.HistoryChart Range=1h Bucket=10s AxisMaximum=1000 Height=200
::: Series Path=barmotor/Power Label="Tiny energy" Aggregation=Integral
::

:: HomeBlaze.History.Components.HistoryChart Range=1h Height=150
::: Series Path=barmotor/CurrentSpeed Label="Peak speed" Aggregation=Maximum
::: Series Path=barmotor/CurrentSpeed Label="Mean speed"
::

:: HomeBlaze.Components.TabLayout
::: Tab Title="Shown tab"
The bar chart of the other tab is hidden while the page loads.
:::
::: Tab Title="Bars tab"
:::: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Kind=Bar Height=200
::::: Series Path=barmotor/Energy Label="Tabbed energy"
::::
:::
::

:: HomeBlaze.Components.GridLayout#mingrid Rows=1 Columns=2
::: Cell Row=0 Column=0
:::: HomeBlaze.History.Components.HistoryChart Range=1h Height=600 MinHeight=420
::::: Series Path=barmotor/CurrentSpeed Label="With minimum"
::::
::: Cell Row=0 Column=1
:::: HomeBlaze.History.Components.HistoryChart Range=1h Height=600
::::: Series Path=barmotor/CurrentSpeed Label="Without minimum"
::::
::

:: HomeBlaze.History.Components.HistoryChart Range=24h Bucket=1h Aggregation=Delta Kind=StackedBar Height=200
::: Series Path=barmotor/Energy Label="Hourly energy"
::
