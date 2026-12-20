package com.arno.a2toolkit

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.time.Instant

class EventAlarmsTest {
    private fun at(text: String) = Instant.parse(text).toEpochMilli()

    @Test
    fun merchantStockRingsOnTheHour() {
        val due = EventAlarms.due(at("2026-11-16T04:32:00Z"), Alerts(false, false, false, 2, 2, merchant = true))!!
        assertEquals(at("2026-11-16T05:00:00Z"), due.at)
        assertEquals(true, due.merchant)
        assertEquals(emptyList<String>(), due.events)
    }

    @Test
    fun eventsRingMinutesBeforeAndMeetTheMerchant() {
        val on = Alerts(shugo = true, invasion = true, rift = false, riftHour = 2, minutes = 2, merchant = true)
        val invasion = EventAlarms.due(at("2026-11-16T04:20:00Z"), on)!!
        assertEquals(at("2026-11-16T04:28:00Z"), invasion.at)
        assertEquals(listOf(EventAlarms.INVASION), invasion.events)
        // Shugo's alert is two minutes before the hour, the merchant's on it.
        val shugo = EventAlarms.due(at("2026-11-16T04:40:00Z"), on)!!
        assertEquals(at("2026-11-16T04:58:00Z"), shugo.at)
        assertEquals(false, shugo.merchant)
        assertEquals(at("2026-11-16T05:00:00Z"), EventAlarms.due(at("2026-11-16T04:58:30Z"), on)!!.at)
        // With no lead they ring together.
        val together = EventAlarms.due(at("2026-11-16T04:40:00Z"), on.copy(minutes = 0, invasion = false))!!
        assertEquals(true, together.merchant)
        assertEquals(listOf(EventAlarms.SHUGO), together.events)
    }

    @Test
    fun nothingChosenNothingDue() {
        assertNull(EventAlarms.due(at("2026-11-16T04:40:00Z"), Alerts(false, false, false, 2, 2)))
    }
}
