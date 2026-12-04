import React, { useState, useEffect } from 'react';
import axios from 'axios';
import Layout from '../../components/Layout';
import api from '../../service/api';
import 'bootstrap/dist/css/bootstrap.min.css';
import { Form, Button } from 'react-bootstrap';
import ListGroup from 'react-bootstrap/ListGroup';

import { ProductList } from '../../components/ProductList';
import { useAuth } from '../../components/Auth/AuthProvider';

import { Toaster, toast } from 'react-hot-toast';
import { ROLE_ADMINISTRATOR, ROLE_CASHIER, User } from '../../models/models';

const emptyUser = (): User => ({ id: '', name: '', lastName: '', email: '', password: '', role: ROLE_CASHIER });

// The API reports problems as RFC 7807 JSON; show its message when it has one.
const errorMessage = (error: unknown, fallback: string): string =>
  (axios.isAxiosError(error) && error.response?.data?.detail) || fallback;

const UserAdministration: React.FC = () => {
  
  const divStyle = {
    borderTop: '2px solid #999',
  };

  const { user: currentUser } = useAuth();
  const [inputs, setInputs] = useState<User>(emptyUser());
  const [users, setUsers] = useState<User[]>([] as User[]);

  const handleChange = (event: { target: { name: any; value: any; }; }) => {
    const name = event.target.name;
    const value = event.target.value;
    setInputs(values => ({...values, [name]: value}));
  }
  
  const handleSubmit = async (event: { preventDefault: () => void; }) => {
    event.preventDefault();

    const user = {id: inputs.id, name: inputs.name, lastName: inputs.lastName, email: inputs.email, password: inputs.password, role: inputs.role};

    try {
      // An empty password on an existing user keeps the current one.
      await api.post(inputs.id ? '/UpdateUser' : '/AddUser', user);
    } catch (error) {
      toast.error(errorMessage(error, 'Error al guardar el usuario'));
      return;
    }

    toast.success('El usuario se guardo con exito');
    loadUsers();
    clear();
  }

  function clear() {
    setInputs(emptyUser());
  }

  async function selectUser(id: string) {
    try {
      const response = await api.get<User>('/GetUserById', { params: { id: id } });

      // The password is never sent back; leaving it empty keeps the current one.
      setInputs({ ...response.data, password: '' });
    } catch (error) {
      toast.error(errorMessage(error, 'Error al cargar el usuario'));
    }
  }

  useEffect(() => {
    loadUsers();
  }, []);

  async function loadUsers() {
    try {
      const response = await api.get<User[]>('/GetUsers');

      setUsers(response.data);
    } catch (error) {
      toast.error(errorMessage(error, 'Error al cargar los usuarios'));
    }
  }

  async function deleteUser(id: string) {
    try {
      await api.delete('/DeleteUser', { params: { id: id } });
    } catch (error) {
      toast.error(errorMessage(error, 'Error al eliminar el usuario'));
      return;
    }

    toast.success('El usuario se elimino con exito');
    loadUsers();
    clear();
  }

  return(
  <Layout>
    <h1 className='h1'>Usuarios</h1>
    <form onSubmit={handleSubmit}>
      <Form.Group className="mb-3" controlId="formBasicEmail">
        <Form.Label>Nombre:</Form.Label>
        <Form.Control type="text" 
        placeholder="Maria" 
        onChange={handleChange} 
        name="name" 
        value={inputs.name || ""} />
      </Form.Group>
      <Form.Group className="mb-3" controlId="formBasicEmail">
        <Form.Label>Apellido:</Form.Label>
        <Form.Control type="text" 
        placeholder="Brown" 
        onChange={handleChange} 
        name="lastName" 
        value={inputs.lastName || ""} />
      </Form.Group>
      <Form.Group className="mb-3" controlId="formBasicEmail">
        <Form.Label>Contraseña:</Form.Label>
        <Form.Control type="password" 
        placeholder={inputs.id ? "Dejar en blanco para no cambiarla" : ""} 
        onChange={handleChange} 
        name="password" 
        required={!inputs.id}
        minLength={8}
        value={inputs.password || ""} />
      </Form.Group>
      <Form.Group className="mb-3" controlId="formBasicEmail">
        <Form.Label>Correo:</Form.Label>
        <Form.Control type="text" 
        placeholder="algo@gmail.com" 
        onChange={handleChange} 
        name="email" 
        value={inputs.email || ""} />
      </Form.Group>
      <Form.Group className="mb-3" controlId="formBasicEmail">
        <Form.Label>Rol:</Form.Label>
        <Form.Select aria-label="Default select example" 
          onChange={handleChange} 
          name="role" 
          value={inputs.role}>
            <option value={ROLE_CASHIER}>Dependiente</option>
            <option value={ROLE_ADMINISTRATOR}>Administrador</option>
        </Form.Select>
      </Form.Group>
      <Button type="submit" variant="primary">Guardar</Button>
      <Button disabled={!inputs.id} type="button" variant="primary" onClick={() => clear()}>Nuevo</Button>
    </form>
    <br/>
    <hr style={divStyle}></hr>
    <ProductList>
        {
        users.map((user, index) => (
                      <ListGroup key={index}>
                        <ListGroup.Item action key={index} onClick={() => {selectUser(user.id);}}>
                          {user.name} {user.lastName} - {user.email} - {user.role}
                          {user.id !== currentUser?.id && (
                            <button className="btn btn-danger btn-sm float-end" onClick={(event) => {event.stopPropagation(); deleteUser(user.id)}}>x</button>
                          )}
                        </ListGroup.Item>
                      </ListGroup>
        ))}
      </ProductList>
      <Toaster />
  </Layout>
  )
};

export default UserAdministration;
