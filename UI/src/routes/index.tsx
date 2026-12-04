import React from 'react';

import { BrowserRouter as Router, Route, Routes as Routes } from 'react-router-dom';
import Dashboard from '../pages/Dashboard';
import Product from '../pages/Product';
import About from '../pages/About';
import Configuration from '../pages/Configuration';
import Combo from '../pages/Combo';
import UserAdministration from '../pages/User';
import Sales from '../pages/Sales';
import BillScreen from '../pages/Bills';
import Login from '../pages/Login';
import RequireAuth from '../components/Auth/RequireAuth';

function AppRoutes() {
  return (
      <Routes>
        <Route path="/login" element={<Login />} />
        <Route path="/" element={<RequireAuth><Dashboard /></RequireAuth>} />
        <Route path="/product" element={<RequireAuth><Product /></RequireAuth>} />
        <Route path="/combo" element={<RequireAuth><Combo /></RequireAuth>} />
        <Route path="/about" element={<RequireAuth><About /></RequireAuth>} />
        <Route path="/configuration" element={<RequireAuth administratorOnly><Configuration /></RequireAuth>} />
        <Route path="/user" element={<RequireAuth administratorOnly><UserAdministration /></RequireAuth>} />
        <Route path="/Bill" element={<RequireAuth><BillScreen /></RequireAuth>} />
        <Route path="/sales" element={<RequireAuth><Sales /></RequireAuth>} />
      </Routes>
  )
};

export default AppRoutes;
