// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

package com.icetea.mauint.designer

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** The host bridge (reveal, open code, save) is given to the designer server's page only. */
class DesignerBrowserTest {
    @Test
    fun theBridgeIsTheDesignerPagesOnly() {
        val origin = "http://127.0.0.1:5123"
        assertTrue(isDesignerPage("http://127.0.0.1:5123/?token=t&file=a", origin))
        assertTrue(isDesignerPage("http://127.0.0.1:5123/", origin))
        assertFalse(isDesignerPage("http://127.0.0.1:51234/", origin))
        assertFalse(isDesignerPage("http://127.0.0.1:5123.evil.example/", origin))
        assertFalse(isDesignerPage("https://example.com/", origin))
        assertFalse(isDesignerPage("http://127.0.0.1:5123/", null))
        assertFalse(isDesignerPage(null, origin))
    }
}
